using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDKBase;
using ASMLite.Editor;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace ASMLite.Tests.Editor
{
    /// <summary>
    /// ASMLiteCtrl_HasCorrectTypeFlags_AndSingleInstance_InGeneratedAsset-LegacyBackupFlags_AreForcedToLocalOnly_WhenPreserved: Generated expression-parameter schema invariants.
    /// Integration category: each test calls Build() and inspects the managed
    /// generated stub asset (ASMLiteAssetPaths.ExprParams), which is the current
    /// delivery source for VRCFury FullController wiring.
    /// </summary>
    [TestFixture]
    [Category("Headless")]
    [Category("Integration")]
    public class ASMLiteExpressionParameterGenerationIntegrationTests
    {
        private const string SuiteName = nameof(ASMLiteExpressionParameterGenerationIntegrationTests);
        private static ASMLiteGeneratedAssetTestIsolation.GeneratedAssetsSnapshot s_classGeneratedAssetsBaseline;
        private ASMLiteGeneratedAssetTestIsolation.GeneratedAssetsSnapshot _testGeneratedAssetsBaseline;
        private AsmLiteTestContext _ctx;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            ASMLiteGeneratedAssetTestIsolation.DeleteTempFolder();
            s_classGeneratedAssetsBaseline = ASMLiteGeneratedAssetTestIsolation.CaptureGeneratedAssets(SuiteName);
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            s_classGeneratedAssetsBaseline?.Restore();
            ASMLiteGeneratedAssetTestIsolation.DeleteTempFolder();
            s_classGeneratedAssetsBaseline = null;
        }

        [SetUp]
        public void SetUp()
        {
            s_classGeneratedAssetsBaseline?.Restore();
            ASMLiteGeneratedAssetTestIsolation.DeleteTempFolder();
            ASMLiteToggleNameBroker.ResetLatestEnrollmentStateForTests();
            ASMLiteToggleNameBroker.ClearPendingRestoreState();
            _testGeneratedAssetsBaseline = ASMLiteGeneratedAssetTestIsolation.CaptureGeneratedAssets(SuiteName);
            _ctx = ASMLiteTestFixtures.CreateTestAvatar();
        }

        [TearDown]
        public void TearDown()
        {
            try
            {
                ASMLiteToggleNameBroker.ClearPendingRestoreState();
                ASMLiteToggleNameBroker.ResetLatestEnrollmentStateForTests();
                ASMLiteTestFixtures.TearDownTestAvatar(_ctx?.AvatarGo);
            }
            finally
            {
                (_testGeneratedAssetsBaseline ?? s_classGeneratedAssetsBaseline)?.Restore();
                ASMLiteGeneratedAssetTestIsolation.DeleteTempFolder();
                _testGeneratedAssetsBaseline = null;
                _ctx = null;
            }
        }

        // ── Helpers ────────────────────────────────────────────────────────────

        private static void AddParam(AsmLiteTestContext ctx, string name,
            VRCExpressionParameters.ValueType type, float defaultValue = 0f)
        {
            var existing = ctx.ParamsAsset.parameters ?? new VRCExpressionParameters.Parameter[0];
            var updated = new VRCExpressionParameters.Parameter[existing.Length + 1];
            existing.CopyTo(updated, 0);
            updated[existing.Length] = new VRCExpressionParameters.Parameter
            {
                name = name,
                valueType = type,
                defaultValue = defaultValue,
                saved = true,
                networkSynced = true,
            };
            ctx.ParamsAsset.parameters = updated;
            EditorUtility.SetDirty(ctx.ParamsAsset);
            AssetDatabase.SaveAssets();
        }

        private VRCExpressionParameters.Parameter[] LoadGeneratedParams()
        {
            var stubAsset = ASMLiteTestFixtures.ReadGeneratedAsset<VRCExpressionParameters>(_ctx.Comp,
                ASMLiteDriftProbe.ParametersObjectRefPath, ASMLiteDriftProbe.ParameterObjectRefPath,
                ASMLiteDriftProbe.ParameterLegacyObjectRefPath);
            Assert.IsNotNull(stubAsset, "Generated VRCExpressionParameters asset must exist after Build().");
            Assert.IsNotNull(stubAsset.parameters, "Generated parameters must not be null after Build().");
            return stubAsset.parameters;
        }

        private AnimatorController LoadGeneratedController()
        {
            var ctrl = ASMLiteTestFixtures.ReadGeneratedAsset<AnimatorController>(_ctx.Comp,
                ASMLiteDriftProbe.ControllerObjectRefPath);
            Assert.IsNotNull(ctrl, "Generated FX controller must exist after Build().");
            return ctrl;
        }

        private static VRC_AvatarParameterDriver LoadSlotDriver(AnimatorController ctrl, string layerName, string stateName)
        {
            var layer = ctrl.layers.FirstOrDefault(l => l.name == layerName);
            Assert.IsNotNull(layer.stateMachine, $"Expected layer '{layerName}' in generated controller.");

            var state = layer.stateMachine.states.FirstOrDefault(s => s.state.name == stateName).state;
            Assert.IsNotNull(state, $"Expected state '{stateName}' in layer '{layerName}'.");

            var driver = state.behaviours.OfType<VRC_AvatarParameterDriver>().SingleOrDefault();
            Assert.IsNotNull(driver, $"Expected one VRCAvatarParameterDriver on state '{stateName}'.");
            return driver;
        }

        [Test, Category("Integration")]
        public void ASMLiteCtrl_HasCorrectTypeFlags_AndSingleInstance_InGeneratedAsset()
        {
            _ctx.Comp.slotCount = 1;
            ASMLiteBuilder.Build(_ctx.Comp);

            var generated = LoadGeneratedParams();

            int ctrlCount = generated.Count(p => p.name == "ASMLite_Ctrl");
            Assert.AreEqual(1, ctrlCount,
                "Generated expression params must contain exactly one ASMLite_Ctrl entry.");

            var ctrl = generated.First(p => p.name == "ASMLite_Ctrl");
            Assert.AreEqual(VRCExpressionParameters.ValueType.Int, ctrl.valueType,
                "ASMLite_Ctrl must have valueType=Int.");
            Assert.IsFalse(ctrl.saved,
                "ASMLite_Ctrl must have saved=false.");
            Assert.IsFalse(ctrl.networkSynced,
                "ASMLite_Ctrl must have networkSynced=false.");
        }

        [Test, Category("Integration")]
        public void BackupParams_HaveLocalOnlyFlags_InGeneratedAsset()
        {
            _ctx.Comp.slotCount = 1;
            AddParam(_ctx, "MyFloat", VRCExpressionParameters.ValueType.Float, 0.75f);
            ASMLiteBuilder.Build(_ctx.Comp);

            var generated = LoadGeneratedParams();
            var bak = generated.FirstOrDefault(p => p.name == "ASMLite_Bak_S1_MyFloat");

            Assert.IsNotNull(bak, "ASMLite_Bak_S1_MyFloat must be present in generated expression params.");
            Assert.AreEqual(VRCExpressionParameters.ValueType.Float, bak.valueType,
                "Backup param valueType must mirror the source avatar param.");
            Assert.AreEqual(0.75f, bak.defaultValue,
                "Backup param defaultValue must mirror the source avatar param.");
            Assert.IsTrue(bak.saved,
                "Backup params must have saved=true so preset values persist across sessions.");
            Assert.IsFalse(bak.networkSynced,
                "Backup params must have networkSynced=false (zero synced budget impact).");
        }

        [Test, Category("Integration")]
        public void LegacyPreservation_HigherSlotBackupsKeptInGeneratedAsset()
        {
            // Build with 2 slots + 1 avatar param so ASMLite_Bak_S2_X is written.
            _ctx.Comp.slotCount = 2;
            AddParam(_ctx, "X", VRCExpressionParameters.ValueType.Int);
            ASMLiteBuilder.Build(_ctx.Comp);

            // Build again with 1 slot -- legacy preservation should keep ASMLite_Bak_S2_X
            // in the generated asset.
            _ctx.Comp.slotCount = 1;
            ASMLiteBuilder.Build(_ctx.Comp);

            var generated = LoadGeneratedParams();
            var legacyBak = generated.FirstOrDefault(p => p.name == "ASMLite_Bak_S2_X");
            Assert.IsNotNull(legacyBak,
                "Legacy backup 'ASMLite_Bak_S2_X' must survive in generated params when slotCount decreases from 2 to 1.");
            Assert.IsTrue(legacyBak.saved, "Preserved legacy backups must remain saved=true.");
            Assert.IsFalse(legacyBak.networkSynced, "Preserved legacy backups must remain networkSynced=false.");
        }

        [Test, Category("Integration")]
        public void GeneratedExpressionParams_NoDuplicateASMLiteEntries_AfterRebuild()
        {
            _ctx.Comp.slotCount = 1;
            AddParam(_ctx, "MyParam", VRCExpressionParameters.ValueType.Int);

            ASMLiteBuilder.Build(_ctx.Comp);
            ASMLiteBuilder.Build(_ctx.Comp);

            var generated = LoadGeneratedParams();

            var duplicates = generated
                .Where(ASMLiteGeneratedOwnershipPolicy.IsGeneratedExpressionParameter)
                .GroupBy(p => p.name)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToList();

            Assert.IsEmpty(duplicates,
                $"No ASMLite_ entry should be duplicated in generated params after two consecutive Build() calls. Found: {string.Join(", ", duplicates)}");
        }

        [Test, Category("Integration")]
        public void GeneratedSchema_UsesSharedCtrlAndLocalDefaultKeys_NoLegacySafeBoolControls()
        {
            _ctx.Comp.slotCount = 2;
            AddParam(_ctx, "Param", VRCExpressionParameters.ValueType.Int, 4f);
            ASMLiteBuilder.Build(_ctx.Comp);

            var generated = LoadGeneratedParams();

            var nonBackupAsmParams = generated
                .Where(p => ASMLiteGeneratedOwnershipPolicy.IsGeneratedExpressionParameter(p) && !p.name.StartsWith("ASMLite_Bak_"))
                .Select(p => p.name)
                .ToList();

            CollectionAssert.AreEquivalent(new[] { "ASMLite_Ctrl" }, nonBackupAsmParams,
                "Literal Clear defaults require no runtime default storage.");
            Assert.IsTrue(generated.All(p => !p.networkSynced), "Removing local defaults must retain zero synced bits.");
            foreach (int slot in new[] { 1, 2 })
            {
                var backup = generated.Single(p => p.name == $"ASMLite_Bak_S{slot}_Param");
                Assert.AreEqual(4f, backup.defaultValue);
                Assert.AreEqual(VRCExpressionParameters.ValueType.Int, backup.valueType);
                Assert.IsTrue(backup.saved);
            }

            Assert.IsFalse(generated.Any(p => p.name != null && p.name.StartsWith("ASMLite_S", System.StringComparison.Ordinal)),
                "Legacy SafeBool-style control params (ASMLite_S*) must not be emitted in generated expression params.");
        }

        [Test, Category("Integration")]
        public void StaleGeneratedCtrlShape_IsNormalizedOnBuild()
        {
            var stubAsset = AssetDatabase.LoadAssetAtPath<VRCExpressionParameters>(ASMLiteAssetPaths.ExprParams);
            Assert.IsNotNull(stubAsset, "Generated VRCExpressionParameters asset must exist for stale-shape setup.");

            // Seed an intentionally stale/invalid control shape to verify build normalization.
            stubAsset.parameters = new[]
            {
                new VRCExpressionParameters.Parameter
                {
                    name = "ASMLite_Ctrl",
                    valueType = VRCExpressionParameters.ValueType.Bool,
                    defaultValue = 1f,
                    saved = true,
                    networkSynced = true,
                },
                new VRCExpressionParameters.Parameter
                {
                    name = "ASMLite_Ctrl",
                    valueType = VRCExpressionParameters.ValueType.Float,
                    defaultValue = 0.5f,
                    saved = true,
                    networkSynced = true,
                }
            };
            EditorUtility.SetDirty(stubAsset);
            AssetDatabase.SaveAssets();

            _ctx.Comp.slotCount = 1;
            ASMLiteBuilder.Build(_ctx.Comp);

            var generated = LoadGeneratedParams();
            int ctrlCount = generated.Count(p => p.name == "ASMLite_Ctrl");
            Assert.AreEqual(1, ctrlCount,
                "Build must normalize stale generated control shape to exactly one ASMLite_Ctrl.");

            var ctrl = generated.First(p => p.name == "ASMLite_Ctrl");
            Assert.AreEqual(VRCExpressionParameters.ValueType.Int, ctrl.valueType,
                "Normalized ASMLite_Ctrl must be Int.");
            Assert.IsFalse(ctrl.saved, "Normalized ASMLite_Ctrl must set saved=false.");
            Assert.IsFalse(ctrl.networkSynced, "Normalized ASMLite_Ctrl must set networkSynced=false.");
        }

        [Test, Category("Integration")]
        public void LegacyBackupFlags_AreForcedToLocalOnly_WhenPreserved()
        {
            Assert.GreaterOrEqual(ASMLiteBuilder.Build(_ctx.Comp), 0);
            var stubAsset = ASMLiteTestFixtures.ReadGeneratedAsset<VRCExpressionParameters>(_ctx.Comp,
                ASMLiteDriftProbe.ParametersObjectRefPath, ASMLiteDriftProbe.ParameterObjectRefPath,
                ASMLiteDriftProbe.ParameterLegacyObjectRefPath);
            stubAsset.parameters = new[]
            {
                stubAsset.parameters.Single(p => p.name == ASMLiteBuilder.CtrlParam),
                new VRCExpressionParameters.Parameter
                {
                    name = "ASMLite_Bak_S2_Legacy",
                    valueType = VRCExpressionParameters.ValueType.Float,
                    defaultValue = 0.33f,
                    saved = false,
                    networkSynced = true,
                }
            };
            EditorUtility.SetDirty(stubAsset);
            AssetDatabase.SaveAssets();

            _ctx.Comp.slotCount = 1;
            AddParam(_ctx, "Current", VRCExpressionParameters.ValueType.Int);
            ASMLiteBuilder.Build(_ctx.Comp);

            var generated = LoadGeneratedParams();
            var legacy = generated.FirstOrDefault(p => p.name == "ASMLite_Bak_S2_Legacy");
            Assert.IsNotNull(legacy,
                "Legacy backup key must remain preserved in generated params even when outside current slot range.");
            Assert.IsTrue(legacy.saved,
                "Preserved legacy backups must be forced to saved=true.");
            Assert.IsFalse(legacy.networkSynced,
                "Preserved legacy backups must be forced to networkSynced=false.");
        }

        [Test, Category("Integration")]
        public void LegacyAliasDiagnostics_CountUnmatchedAndMalformedWithoutWiringWrongLoadPaths()
        {
            const string deterministicSource = "ASM_VF_Menu_Cape__TestAvatar_ASMLite";
            const string unmatchedLegacy = "ASMLite_Bak_S1_LegacyBrokered_Menu/Cape";

            Assert.GreaterOrEqual(ASMLiteBuilder.Build(_ctx.Comp), 0);
            var stubAsset = ASMLiteTestFixtures.ReadGeneratedAsset<VRCExpressionParameters>(_ctx.Comp,
                ASMLiteDriftProbe.ParametersObjectRefPath, ASMLiteDriftProbe.ParameterObjectRefPath,
                ASMLiteDriftProbe.ParameterLegacyObjectRefPath);
            stubAsset.parameters = new[]
            {
                stubAsset.parameters.Single(p => p.name == ASMLiteBuilder.CtrlParam),
                new VRCExpressionParameters.Parameter { name = unmatchedLegacy, valueType = VRCExpressionParameters.ValueType.Float, defaultValue = 0.1f, saved = true, networkSynced = true },
                new VRCExpressionParameters.Parameter { name = "ASMLite_Bak_S_", valueType = VRCExpressionParameters.ValueType.Float, defaultValue = 0.2f, saved = true, networkSynced = true },
            };
            EditorUtility.SetDirty(stubAsset);
            AssetDatabase.SaveAssets();

            AddParam(_ctx, deterministicSource, VRCExpressionParameters.ValueType.Float, 0.5f);
            _ctx.Comp.slotCount = 1;

            ASMLiteBuilder.Build(_ctx.Comp);

            var generatedCtrl = LoadGeneratedController();
            var loadDriver = LoadSlotDriver(generatedCtrl, "ASMLite_Slot1", "LoadSlot1");
            Assert.IsFalse(loadDriver.parameters.Any(p => p.type == VRC_AvatarParameterDriver.ChangeType.Copy && p.source == unmatchedLegacy && p.name == deterministicSource),
                "Unmatched legacy backup aliases must not be wired into deterministic load path.");

            var generatedParams = LoadGeneratedParams();
            Assert.IsTrue(generatedParams.Any(p => p.name == unmatchedLegacy),
                "Unmatched but well-formed legacy backup should remain preserved.");
            Assert.IsFalse(generatedParams.Any(p => p.name == "ASMLite_Bak_S_"),
                "Malformed legacy backup names must be excluded from regenerated expression params.");

            var report = ASMLiteBuilder.GetLatestLegacyAliasContinuityReport();
            Assert.GreaterOrEqual(report.UnmatchedCount, 1, "Unmatched continuity counter must include aliases with no broker mapping.");
            Assert.GreaterOrEqual(report.MalformedCount, 1, "Malformed continuity counter must include invalid legacy backup names.");
        }

        [Test, Category("Integration")]
        public void LegacyAliasDiagnostics_KeepGeneratedExpressionParamsDistinctWhilePreservingUnmatchedState()
        {
            const string deterministicSource = "ASM_VF_Menu_Cape__TestAvatar_ASMLite";
            const string unmatchedLegacy = "ASMLite_Bak_S1_LegacyBrokered_Menu/Cape";

            Assert.GreaterOrEqual(ASMLiteBuilder.Build(_ctx.Comp), 0);
            var stubAsset = ASMLiteTestFixtures.ReadGeneratedAsset<VRCExpressionParameters>(_ctx.Comp,
                ASMLiteDriftProbe.ParametersObjectRefPath, ASMLiteDriftProbe.ParameterObjectRefPath,
                ASMLiteDriftProbe.ParameterLegacyObjectRefPath);
            stubAsset.parameters = new[]
            {
                stubAsset.parameters.Single(p => p.name == ASMLiteBuilder.CtrlParam),
                new VRCExpressionParameters.Parameter { name = unmatchedLegacy, valueType = VRCExpressionParameters.ValueType.Float, defaultValue = 0.1f, saved = true, networkSynced = true },
                new VRCExpressionParameters.Parameter { name = $"ASMLite_Bak_S1_{deterministicSource}", valueType = VRCExpressionParameters.ValueType.Float, defaultValue = 0.2f, saved = true, networkSynced = true },
            };
            EditorUtility.SetDirty(stubAsset);
            AssetDatabase.SaveAssets();

            AddParam(_ctx, deterministicSource, VRCExpressionParameters.ValueType.Float, 0.5f);
            _ctx.Comp.slotCount = 1;

            ASMLiteBuilder.Build(_ctx.Comp);

            var generatedParams = LoadGeneratedParams();
            var duplicateNames = generatedParams
                .Where(p => p != null && !string.IsNullOrWhiteSpace(p.name))
                .GroupBy(p => p.name)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key)
                .ToArray();

            CollectionAssert.Contains(generatedParams.Select(p => p.name).ToArray(), unmatchedLegacy,
                "Unmatched but well-formed legacy aliases must still survive in the generated expression parameter asset.");
            Assert.AreEqual(0, duplicateNames.Length,
                "Legacy preservation must not emit duplicate expression-parameter names when current deterministic backups overlap with preserved legacy keys.");

            const string original = "LegacyBrokered_Menu/Hat";
            const string owned = "ASMLite_Bak_S1_" + original;
            const string compatible = "ASMLite_Bak_S02_" + original;
            const string incompatible = "ASMLite_Bak_S+1_" + original;
            var workingParams = AssetDatabase.LoadAssetAtPath<VRCExpressionParameters>(
                ASMLiteAssetPaths.ResolveGeneratedPath(_ctx.Comp, ASMLiteAssetPaths.ExprParams));
            workingParams.parameters = new[]
            {
                workingParams.parameters.Single(p => p.name == ASMLiteBuilder.CtrlParam),
                new VRCExpressionParameters.Parameter { name = owned, valueType = VRCExpressionParameters.ValueType.Bool },
                new VRCExpressionParameters.Parameter { name = compatible, valueType = VRCExpressionParameters.ValueType.Bool },
                new VRCExpressionParameters.Parameter { name = incompatible, valueType = VRCExpressionParameters.ValueType.Float, defaultValue = 0.25f },
            };
            EditorUtility.SetDirty(workingParams);
            AssetDatabase.SaveAssets();

            string assigned = EnrollLegacyToggle(original);
            _ctx.Comp.slotCount = 2;
            ASMLiteTestFixtures.SetExpressionParams(_ctx,
                new VRCExpressionParameters.Parameter { name = original, valueType = VRCExpressionParameters.ValueType.Bool, defaultValue = 1f, saved = true, networkSynced = true },
                new VRCExpressionParameters.Parameter { name = assigned, valueType = VRCExpressionParameters.ValueType.Bool, defaultValue = 0f, saved = true, networkSynced = true });
            Assert.AreEqual(2, ASMLiteBuilder.Build(_ctx.Comp));

            var schema = LoadGeneratedParams();
            var state = schema.ToDictionary(p => p.name, p => p.defaultValue, StringComparer.Ordinal);
            var mismatchedCell = schema.Single(p => p.name == incompatible);
            Assert.AreEqual(VRCExpressionParameters.ValueType.Float, mismatchedCell.valueType);
            Assert.IsTrue(mismatchedCell.saved);
            Assert.IsFalse(mismatchedCell.networkSynced);

            var controller = LoadGeneratedController();
            for (int slot = 1; slot <= 2; slot++)
            {
                var save = LoadSlotDriver(controller, $"ASMLite_Slot{slot}", $"SaveSlot{slot}");
                var load = LoadSlotDriver(controller, $"ASMLite_Slot{slot}", $"LoadSlot{slot}");
                var reset = LoadSlotDriver(controller, $"ASMLite_Slot{slot}", $"ResetSlot{slot}");

                if (slot == 2)
                {
                    // An earlier installation may have persisted only the legacy cell.
                    state[compatible] = 1f;
                    ApplyDriver(load, state);
                    Assert.AreEqual(1f, state[assigned], "Load must still read a distinct, type-compatible legacy cell.");
                    state[compatible] = 0f;
                }

                state[original] = 0f;
                state[assigned] = 1f;
                ApplyDriver(save, state);
                if (slot == 2)
                    Assert.AreEqual(1f, state[compatible], "Save must mirror a distinct, type-compatible legacy cell.");
                state[original] = 1f;
                state[assigned] = 0f;
                ApplyDriver(load, state);
                Assert.AreEqual(0f, state[original], "Save then Load must restore the original parameter's own saved value.");
                Assert.AreEqual(1f, state[assigned], "Save then Load must restore the assigned parameter's own saved value.");

                ApplyDriver(reset, state);
                Assert.AreEqual(1f, state[original], "Clear must reset the original live parameter.");
                Assert.AreEqual(0f, state[assigned], "Clear must reset the assigned live parameter.");
                if (slot == 2)
                    Assert.AreEqual(0f, state[compatible], "Clear must reset a distinct, type-compatible legacy cell.");
                state[original] = 0f;
                state[assigned] = 1f;
                ApplyDriver(load, state);
                Assert.AreEqual(1f, state[original], "Clear then Load must restore the original parameter's own default.");
                Assert.AreEqual(0f, state[assigned], "Clear then Load must restore the assigned parameter's own default.");
                Assert.AreEqual(0.25f, state[incompatible], "No driver may overwrite the incompatible legacy cell.");
            }
            Assert.IsTrue(ASMLiteBuilder.TryDetachToDirectDelivery(_ctx.Comp, out string detail), detail);
            var delivered = _ctx.ParamsAsset.parameters.Single(p => p.name == compatible);
            Assert.IsTrue(delivered.saved && !delivered.networkSynced);
            var detachedLoad = LoadSlotDriver(_ctx.Ctrl, "ASMLite_Slot2", "LoadSlot2");
            Assert.IsTrue(detachedLoad.parameters.Any(p => p.name == assigned && p.source == compatible));
            Assert.IsFalse(detachedLoad.parameters.Any(p => p.name == assigned && p.source == owned));
        }

        private string EnrollLegacyToggle(string original)
        {
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            Type FindType(string name) => AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType(name)).First(type => type != null);

            var furyType = FindType("VF.Model.VRCFury");
            var toggleType = FindType("VF.Model.Feature.Toggle");
            var toggle = Activator.CreateInstance(toggleType);
            toggleType.GetField("useGlobalParam", fields).SetValue(toggle, false);
            toggleType.GetField("globalParam", fields).SetValue(toggle, original);
            toggleType.GetField("name", fields).SetValue(toggle, "Hat");
            toggleType.GetField("saved", fields).SetValue(toggle, true);
            furyType.GetField("content", fields).SetValue(_ctx.AvatarGo.AddComponent(furyType), toggle);
            ASMLiteToggleNameBroker.EnrollForBuildRequest();
            return ASMLiteToggleNameBroker.GetLatestGlobalParamMappings()
                .Single(mapping => mapping.OriginalGlobalParam == original).AssignedGlobalParam;
        }

        private static void ApplyDriver(VRC_AvatarParameterDriver driver, Dictionary<string, float> state)
        {
            foreach (var operation in driver.parameters)
            {
                switch (operation.type)
                {
                    case VRC_AvatarParameterDriver.ChangeType.Copy:
                        state[operation.name] = state[operation.source];
                        break;
                    case VRC_AvatarParameterDriver.ChangeType.Set:
                        state[operation.name] = operation.value;
                        break;
                    default:
                        Assert.Fail($"Unexpected driver operation: {operation.type}");
                        break;
                }
            }
        }

        [Test, Category("Integration")]
        public void ExclusionsEnabled_RemovePreviouslyGeneratedExcludedBackupsFromExpressionAsset()
        {
            _ctx.Comp.slotCount = 2;
            const string plainName = "DropB";
            const string paddedName = " DropB ";
            AddParam(_ctx, "KeepA", VRCExpressionParameters.ValueType.Int, 3f);
            AddParam(_ctx, plainName, VRCExpressionParameters.ValueType.Float, 0.75f);
            AddParam(_ctx, paddedName, VRCExpressionParameters.ValueType.Float, 0.25f);

            _ctx.Comp.useParameterExclusions = false;
            Assert.AreEqual(3, ASMLiteBuilder.Build(_ctx.Comp));
            var baselineNames = LoadGeneratedParams().Select(p => p.name).ToHashSet();

            _ctx.Comp.useParameterExclusions = true;
            _ctx.Comp.excludedParameterNames = new[] { paddedName, paddedName, " GhostMissing ", " \t" };
            Assert.AreEqual(2, ASMLiteBuilder.Build(_ctx.Comp));
            var names = LoadGeneratedParams().Select(p => p.name).ToHashSet();

            CollectionAssert.Contains(names, "ASMLite_Ctrl");
            foreach (int slot in new[] { 1, 2 })
            {
                string removed = $"ASMLite_Bak_S{slot}_{paddedName}";
                CollectionAssert.Contains(baselineNames, removed, "The exact key must have existed before exclusions were enabled.");
                CollectionAssert.DoesNotContain(names, removed, "An excluded backup must not reappear as preserved legacy storage.");
                CollectionAssert.Contains(names, $"ASMLite_Bak_S{slot}_{plainName}", "The whitespace-distinct sibling remains selected.");
                CollectionAssert.Contains(names, $"ASMLite_Bak_S{slot}_KeepA");
            }

            AddParam(_ctx, "Go/Float", VRCExpressionParameters.ValueType.Float);
            AddParam(_ctx, "Go/VRCEmote", VRCExpressionParameters.ValueType.Int);
            AddParam(_ctx, "Go/Height", VRCExpressionParameters.ValueType.Float);
            AddParam(_ctx, "VRCEmote", VRCExpressionParameters.ValueType.Int);
            _ctx.Comp.useParameterExclusions = false;
            _ctx.Comp.includeGoGoLocoEmoteParameters = true;
            Assert.AreEqual(7, ASMLiteBuilder.Build(_ctx.Comp));
            var optedIn = LoadGeneratedParams().Select(p => p.name).ToHashSet();
            var budget = ASMLiteBuilder.CalculateParameterBudget(_ctx.AvDesc,
                ASMLiteMigrationContinuityService.CaptureCustomizationSnapshot(_ctx.Comp));

            _ctx.Comp.includeGoGoLocoEmoteParameters = false;
            var preview = ASMLiteBuilder.CalculateParameterBudget(_ctx.AvDesc,
                ASMLiteMigrationContinuityService.CaptureCustomizationSnapshot(_ctx.Comp));
            Assert.AreEqual(budget.OriginalCount, preview.OriginalCount);
            Assert.AreEqual(4, budget.Contribution - preview.Contribution);
            Assert.AreEqual(5, ASMLiteBuilder.Build(_ctx.Comp));
            var automatic = LoadGeneratedParams().Select(p => p.name).ToHashSet();
            var fx = LoadGeneratedController();
            foreach (int slot in new[] { 1, 2 })
            {
                var save = LoadSlotDriver(fx, $"ASMLite_Slot{slot}", $"SaveSlot{slot}");
                CollectionAssert.IsSubsetOf(new[] { "Go/Height", "VRCEmote" }, save.parameters.Select(p => p.source).ToArray());
                foreach (string key in new[] { "Go/Float", "Go/VRCEmote" })
                {
                    string backup = $"ASMLite_Bak_S{slot}_{key}";
                    CollectionAssert.Contains(optedIn, backup);
                    CollectionAssert.DoesNotContain(automatic, backup);
                    foreach (var state in fx.layers.Single(l => l.name == $"ASMLite_Slot{slot}").stateMachine.states)
                    foreach (var driver in state.state.behaviours.OfType<VRC_AvatarParameterDriver>())
                        Assert.IsFalse(driver.parameters.Any(p => p.name == key || p.source == key || p.name == backup || p.source == backup),
                            $"{state.state.name} must not touch {key} or its old backup.");
                }
            }

            _ctx.Comp.includeGoGoLocoEmoteParameters = true;
            _ctx.Comp.useParameterExclusions = true;
            _ctx.Comp.excludedParameterNames = new[] { "Go/Float" };
            Assert.AreEqual(6, ASMLiteBuilder.Build(_ctx.Comp));
            var manual = LoadGeneratedParams().Select(p => p.name).ToHashSet();
            CollectionAssert.DoesNotContain(manual, "ASMLite_Bak_S1_Go/Float");
            CollectionAssert.Contains(manual, "ASMLite_Bak_S1_Go/VRCEmote");
        }
    }
}
