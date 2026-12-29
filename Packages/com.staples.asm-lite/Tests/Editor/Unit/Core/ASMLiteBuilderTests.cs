using NUnit.Framework;
using ASMLite;
using ASMLite.Editor;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using System.Linq;
using System.Collections.Generic;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDKBase;

namespace ASMLite.Tests.Editor
{
    /// <summary>
    /// Regression tests for ASMLiteBuilder public surface.
    /// These are EditMode tests: no Play mode or asset pipeline required.
    /// </summary>
    [TestFixture]
    [Category("Headless")]
    public class ASMLiteBuilderTests
    {
        // ── Validate() ────────────────────────────────────────────────────────

        // null component -- must not throw NullReferenceException
        [Test]
        public void Validate_NullComponent_ReturnsError_NotNullReferenceException()
        {
            string result = null;
            Assert.DoesNotThrow(() => result = ASMLiteBuilder.Validate(null),
                "Validate(null) must not throw NullReferenceException");
            Assert.IsNotNull(result, "Validate(null) must return a non-null error string");
        }

        [Test]
        [TestCase(1)]
        [TestCase(4)]
        [TestCase(8)]
        public void Validate_ReturnsNull_ForAllValidSlotCounts(int slotCount)
        {
            var go = new GameObject("TestAvatar");
            var component = go.AddComponent<ASMLiteComponent>();
            component.slotCount = slotCount;

            Assert.IsNull(ASMLiteBuilder.Validate(component));

            Object.DestroyImmediate(go);
        }

        [TestCase(0)]
        [TestCase(-1)]
        [TestCase(9)]
        [TestCase(100)]
        public void Validate_ReturnsError_ForAllInvalidSlotCounts(int slotCount)
        {
            var go = new GameObject("TestAvatar");
            var component = go.AddComponent<ASMLiteComponent>();
            component.slotCount = slotCount;

            string result = ASMLiteBuilder.Validate(component);

            Assert.IsNotNull(result, $"Expected error for slotCount={slotCount}");
            StringAssert.Contains("[ASM-Lite]", result);
            StringAssert.Contains("slotCount", result);
            StringAssert.Contains(slotCount.ToString(), result);

            Object.DestroyImmediate(go);
        }

        // ── CompactInt artifact coverage ─────────────────────────────────────

        [Test]
        public void ShippedTemplates_OnlyDeclareControl_AndRetainEveryMenuSlotsAcknowledgement()
        {
            var expression = AssetDatabase.LoadAssetAtPath<VRCExpressionParameters>(ASMLiteAssetPaths.ExprParams);
            var exprControl = expression.parameters.Single();
            Assert.AreEqual(ASMLiteBuilder.CtrlParam, exprControl.name);
            Assert.AreEqual(VRCExpressionParameters.ValueType.Int, exprControl.valueType);
            Assert.AreEqual(0, exprControl.defaultValue);
            Assert.IsFalse(exprControl.saved);
            Assert.IsFalse(exprControl.networkSynced);

            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ASMLiteAssetPaths.FXController);
            var fxControl = controller.parameters.Single();
            Assert.AreEqual(ASMLiteBuilder.CtrlParam, fxControl.name);
            Assert.AreEqual(AnimatorControllerParameterType.Int, fxControl.type);
            Assert.AreEqual(0, fxControl.defaultInt);

            var rootMenu = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(ASMLiteAssetPaths.Menu);
            var presets = rootMenu.controls.Single().subMenu;
            Assert.IsNotEmpty(presets.controls);
            Assert.AreEqual(presets.controls.Count, controller.layers.Length);
            for (int slot = 1; slot <= presets.controls.Count; slot++)
            {
                float save = slot * 3 - 2, load = slot * 3 - 1, clear = slot * 3;
                AssertSlotMenuEncoding(presets, slot, save, load, clear);
                AssertLayerTransitionEncoding(controller, slot, save, load, clear);

                var machine = FindSlotLayer(controller, slot).stateMachine;
                var idle = FindState(machine, "Idle");
                Assert.AreSame(idle, machine.defaultState);
                Assert.IsEmpty(idle.behaviours);
                Assert.AreEqual(4, machine.states.Length);
                foreach (var state in machine.states.Select(child => child.state).Where(state => state != idle))
                {
                    var driver = (VRC_AvatarParameterDriver)state.behaviours.Single();
                    var ack = driver.parameters.Single();
                    Assert.IsTrue(driver.localOnly);
                    Assert.AreEqual(VRC_AvatarParameterDriver.ChangeType.Set, ack.type);
                    Assert.AreEqual(ASMLiteBuilder.CtrlParam, ack.name);
                    Assert.IsTrue(string.IsNullOrEmpty(ack.source));
                    Assert.AreEqual(0, ack.value);
                    Assert.AreSame(idle, state.transitions.Single().destinationState);
                }
            }
        }

        [TestCase(VRCExpressionParameters.ValueType.Bool)]
        [TestCase(VRCExpressionParameters.ValueType.Int)]
        public void CompactInt_MenuAndController_UseCompatibleActionValues(VRCExpressionParameters.ValueType sourceType)
        {
            var ctx = ASMLiteTestFixtures.CreateTestAvatar();
            try
            {
                ctx.Comp.slotCount = 8;
                ASMLiteTestFixtures.AddExpressionParam(ctx, "Compact_Protocol_Param", sourceType, 1f);

                int buildResult = ASMLiteBuilder.Build(ctx.Comp);
                Assert.GreaterOrEqual(buildResult, 0, "Compact-int uniqueness artifact test setup build should succeed.");

                var rootMenu = LoadGeneratedRootMenuOrFail(ctx.Comp);
                var presetsMenu = rootMenu.controls[0].subMenu;
                Assert.IsNotNull(presetsMenu, "Generated root menu should point at the presets wrapper menu.");

                var controller = LoadGeneratedFxControllerOrFail(ctx.Comp);
                AssertSlotMenuEncoding(presetsMenu, slot: 1, expectedSave: 1f, expectedLoad: 2f, expectedClear: 3f);
                AssertSlotMenuEncoding(presetsMenu, slot: 8, expectedSave: 22f, expectedLoad: 23f, expectedClear: 24f);
                AssertLayerTransitionEncoding(controller, slot: 1, expectedSave: 1f, expectedLoad: 2f, expectedClear: 3f);
                AssertLayerTransitionEncoding(controller, slot: 8, expectedSave: 22f, expectedLoad: 23f, expectedClear: 24f);
                var seenValues = new HashSet<float>();

                for (int slot = 1; slot <= 8; slot++)
                {
                    var slotMenu = presetsMenu.controls[slot - 1].subMenu;
                    Assert.IsNotNull(slotMenu, $"Generated slot menu for slot {slot} should exist.");

                    var saveConfirm = slotMenu.controls[0].subMenu.controls[0];
                    var loadControl = slotMenu.controls[1];
                    var clearConfirm = slotMenu.controls[2].subMenu.controls[0];

                    foreach (var control in new[] { saveConfirm, loadControl, clearConfirm })
                    {
                        Assert.AreEqual(ASMLiteBuilder.CtrlParam, control.parameter?.name,
                            $"Generated action control '{control.name}' for slot {slot} should use the shared ASM-Lite control parameter.");
                        Assert.Greater(control.value, 0f,
                            $"Generated action control '{control.name}' for slot {slot} should use a positive encoded value, leaving 0 as the idle state.");
                        Assert.IsTrue(seenValues.Add(control.value),
                            $"Generated action control value {control.value} for slot {slot} should be unique across all Save/Load/Clear buttons.");
                    }

                    AssertLayerTransitionEncoding(controller, slot,
                        saveConfirm.value, loadControl.value, clearConfirm.value);
                    var layer = FindSlotLayer(controller, slot);
                    var idleState = FindState(layer.stateMachine, "Idle");
                    Assert.IsNotNull(idleState, $"Generated slot layer {slot} should contain an Idle state.");
                    Assert.IsFalse(idleState.transitions.Any(t => t.conditions.Any(c => c.threshold == 0f)),
                        $"Generated slot layer {slot} should not wire any action transition to encoded idle value 0.");
                }
            }
            finally
            {
                ASMLiteTestFixtures.TearDownTestAvatar(ctx?.AvatarGo);
            }
        }

        // ── Expression param schema preservation ─────────────────────────────

        [Test]
        public void BuildBackupParamNamesWithLegacyPreservation_IgnoresLegacyControlParams()
        {
            var avatarParamNames = new List<string> { "ToggleA" };
            var existingNames = new[]
            {
                "ASMLite_S1_Save",
                "ASMLite_Ctrl",
                "ASMLite_Bak_S1_Obsolete"
            };

            var result = BuildBackupNames(1, avatarParamNames, existingNames);

            Assert.IsFalse(result.Contains("ASMLite_S1_Save"), "Legacy SafeBool control key should not be preserved");
            Assert.IsFalse(result.Contains("ASMLite_Ctrl"), "Legacy shared control key should not be preserved as a backup entry");
            Assert.IsTrue(result.Contains("ASMLite_Bak_S1_Obsolete"), "Legacy backup key should be preserved");
            Assert.IsTrue(result.Contains("ASMLite_Bak_S1_ToggleA"), "Current backup key should be present");
        }

        // ── BuildBackupParamNamesWithLegacyPreservation edge cases ──

        // null existingParamNames -- first build, no prior asset
        [Test]
        public void BuildBackupParamNames_NullExistingParamNames_ReturnsCurrentSchemaOnly()
        {
            var avatarParamNames = new List<string> { "ToggleHat", "HairHue" };

            var result = BuildBackupNames(2, avatarParamNames, null);

            Assert.AreEqual(4, result.Count, "2 slots x 2 params = 4 entries");
            Assert.IsTrue(result.Contains("ASMLite_Bak_S1_ToggleHat"));
            Assert.IsTrue(result.Contains("ASMLite_Bak_S1_HairHue"));
            Assert.IsTrue(result.Contains("ASMLite_Bak_S2_ToggleHat"));
            Assert.IsTrue(result.Contains("ASMLite_Bak_S2_HairHue"));
        }

        // duplicate names in existingParamNames -- result must deduplicate
        [Test]
        public void BuildBackupParamNames_DuplicatesInExisting_ResultIsDeduped()
        {
            var avatarParamNames = new List<string> { "Hat" };
            // Stale asset contains the same entry twice.
            var existingNames = new[]
            {
                "ASMLite_Bak_S1_OldParam",
                "ASMLite_Bak_S1_OldParam",  // duplicate
            };

            var result = BuildBackupNames(1, avatarParamNames, existingNames);

            var oldParamOccurrences = result.Count(n => n == "ASMLite_Bak_S1_OldParam");
            Assert.AreEqual(1, oldParamOccurrences, "Duplicate existing entry must appear exactly once");

            // No duplicates anywhere.
            var dupeCount = result.GroupBy(n => n).Count(g => g.Count() > 1);
            Assert.AreEqual(0, dupeCount, "Result must not contain any duplicate names");
        }

        // empty avatarParamNames -- avatar has no expression params
        [Test]
        public void BuildBackupParamNames_EmptyAvatarParamNames_ReturnsLegacyOnlyOrEmpty()
        {
            var avatarParamNames = new List<string>();
            var existingNames = new[]
            {
                "ASMLite_Bak_S1_OldParam",
            };

            var result = BuildBackupNames(2, avatarParamNames, existingNames);

            // No current-schema entries (no avatar params to back up).
            Assert.AreEqual(0, result.Count(n => n.StartsWith("ASMLite_Bak_S1_") && n != "ASMLite_Bak_S1_OldParam"),
                "No current schema entries expected when avatarParamNames is empty");

            // Legacy backup still preserved.
            Assert.IsTrue(result.Contains("ASMLite_Bak_S1_OldParam"), "Legacy backup must be preserved even with empty avatar params");
        }

        [Test]
        public void BuildBackupParamNames_MalformedLegacyBackups_AreExcluded()
        {
            var result = BuildBackupNames(
                slotCount: 1,
                avatarParamNames: new List<string> { "Current" },
                existingParamNames: new[]
                {
                    "ASMLite_Bak_S1_ValidLegacy",
                    "ASMLite_Bak_S_",
                    "ASMLite_Bak_SA_NotANumber",
                    "ASMLite_Bak_S2",
                    "ASMLite_Bak_S0_ZeroSlot",
                });

            Assert.IsTrue(result.Contains("ASMLite_Bak_S1_Current"), "Current schema backup should be generated.");
            Assert.IsTrue(result.Contains("ASMLite_Bak_S1_ValidLegacy"), "Valid legacy backup should still be preserved.");
            Assert.IsFalse(result.Contains("ASMLite_Bak_S_"), "Malformed backup without slot/source should be dropped.");
            Assert.IsFalse(result.Contains("ASMLite_Bak_SA_NotANumber"), "Malformed backup with non-numeric slot should be dropped.");
            Assert.IsFalse(result.Contains("ASMLite_Bak_S2"), "Malformed backup without source segment should be dropped.");
            Assert.IsFalse(result.Contains("ASMLite_Bak_S0_ZeroSlot"), "Malformed backup with slot 0 should be dropped.");
        }

        [Test]
        public void BuildBackupNamePlan_ReportsMappedUnmatchedAndMalformedAliases_WithoutDuplicateOutputs()
        {
            var avatarParams = new List<VRCExpressionParameters.Parameter>
            {
                new VRCExpressionParameters.Parameter { name = "ASM_VF_Menu_Hat__Avatar", valueType = VRCExpressionParameters.ValueType.Bool },
                new VRCExpressionParameters.Parameter { name = "CurrentOnly", valueType = VRCExpressionParameters.ValueType.Float },
            };

            var plan = ASMLiteMigrationContinuityService.BuildBackupNamePlan(
                slotCount: 1,
                avatarParams: avatarParams,
                existingParameters: new[]
                {
                    new VRCExpressionParameters.Parameter { name = "ASMLite_Bak_S1_VF_Menu/Hat", valueType = VRCExpressionParameters.ValueType.Bool },
                    new VRCExpressionParameters.Parameter { name = "ASMLite_Bak_S2_LegacyUnmatched", valueType = VRCExpressionParameters.ValueType.Int },
                    new VRCExpressionParameters.Parameter { name = "ASMLite_Bak_S_", valueType = VRCExpressionParameters.ValueType.Int },
                    new VRCExpressionParameters.Parameter { name = "ASMLite_Bak_S1_ASM_VF_Menu_Hat__Avatar", valueType = VRCExpressionParameters.ValueType.Bool },
                },
                brokerMappings: new[]
                {
                    new ASMLiteToggleNameBroker.GlobalParamMapping("VF_Menu/Hat", "ASM_VF_Menu_Hat__Avatar"),
                },
                excludedCanonicalNames: null);

            var names = plan.Backups.Select(p => p.name).ToArray();
            CollectionAssert.Contains(names, "ASMLite_Bak_S1_ASM_VF_Menu_Hat__Avatar",
                "The deterministic backup key should appear exactly once even when legacy assets already contain it.");
            CollectionAssert.Contains(names, "ASMLite_Bak_S1_VF_Menu/Hat",
                "Mapped legacy aliases should remain preserved in the continuity plan.");
            CollectionAssert.Contains(names, "ASMLite_Bak_S2_LegacyUnmatched",
                "Unmatched but well-formed legacy aliases should remain preserved and inert in the continuity plan.");

            Assert.AreEqual(1, plan.Report.MappedCount,
                "Mapped continuity count should include aliases that remap onto deterministic source parameters.");
            Assert.AreEqual(1, plan.Report.MirroredCount,
                "Mirrored continuity count should match the mapped legacy alias bindings emitted for save/load/reset.");
            Assert.AreEqual(1, plan.Report.UnmatchedCount,
                "Unmatched continuity count should only include well-formed aliases with no valid deterministic destination.");
            Assert.AreEqual(1, plan.Report.MalformedCount,
                "Malformed continuity count should include invalid legacy backup names that are excluded from the plan.");
            Assert.AreEqual(1, plan.LegacyAliasBindings.Count,
                "Only mapped legacy aliases should create behavior-affecting continuity bindings.");
            Assert.AreEqual("ASM_VF_Menu_Hat__Avatar", plan.LegacyAliasBindings[0].SourceParamName,
                "Mapped continuity bindings should target the deterministic enrolled source parameter.");

            var duplicateCount = names.GroupBy(name => name).Count(group => group.Count() > 1);
            Assert.AreEqual(0, duplicateCount,
                "Continuity extraction must not emit duplicate backup parameter names when legacy and deterministic schemas overlap.");

            const string original = "VF_Menu/Hat";
            const string assigned = "ASM_VF_Menu_Hat__Avatar";
            const string owned = "ASMLite_Bak_S1_" + original;
            const string safe = "ASMLite_Bak_S01_" + original;
            const string incompatible = "ASMLite_Bak_S+1_" + original;
            const string inactive = "ASMLite_Bak_S2_" + original;
            avatarParams.Add(new VRCExpressionParameters.Parameter { name = original, valueType = VRCExpressionParameters.ValueType.Bool, defaultValue = 1f });
            var guarded = ASMLiteMigrationContinuityService.BuildBackupNamePlan(
                1, avatarParams,
                new[]
                {
                    new VRCExpressionParameters.Parameter { name = owned, valueType = VRCExpressionParameters.ValueType.Bool },
                    new VRCExpressionParameters.Parameter { name = safe, valueType = VRCExpressionParameters.ValueType.Bool },
                    new VRCExpressionParameters.Parameter { name = incompatible, valueType = VRCExpressionParameters.ValueType.Float, defaultValue = 0.25f },
                    new VRCExpressionParameters.Parameter { name = inactive, valueType = VRCExpressionParameters.ValueType.Bool },
                },
                new[] { new ASMLiteToggleNameBroker.GlobalParamMapping(original, assigned) },
                null);
            CollectionAssert.AreEqual(new[] { safe }, guarded.LegacyAliasBindings.Select(binding => binding.LegacyBackupName),
                "Only an unclaimed, active, type-compatible physical cell can mirror the assigned source.");
            Assert.AreEqual(4, guarded.Report.MappedCount);
            Assert.AreEqual(1, guarded.Report.MirroredCount);
            Assert.AreEqual(1f, guarded.Backups.Single(p => p.name == owned).defaultValue,
                "The canonical owner supplies the storage schema, not a mapped alias.");
            var inert = guarded.Backups.Single(p => p.name == incompatible);
            Assert.AreEqual(VRCExpressionParameters.ValueType.Float, inert.valueType);
            Assert.AreEqual(0.25f, inert.defaultValue);
            CollectionAssert.Contains(guarded.Backups.Select(p => p.name), inactive,
                "An inactive, mapped backup stays saved for future slot expansion.");
        }

        private static List<string> BuildBackupNames(int slotCount, List<string> avatarParamNames, string[] existingParamNames)
        {
            return ASMLiteMigrationContinuityService.BuildBackupNamePlan(
                slotCount,
                avatarParamNames.Select(name => new VRCExpressionParameters.Parameter { name = name }).ToList(),
                existingParamNames?.Select(name => new VRCExpressionParameters.Parameter { name = name }).ToArray(),
                null, null).Backups.Select(p => p.name).ToList();
        }

        private static VRCExpressionsMenu LoadGeneratedRootMenuOrFail(ASMLiteComponent component)
        {
            var menu = ASMLiteTestFixtures.ReadGeneratedAsset<VRCExpressionsMenu>(component,
                ASMLiteDriftProbe.MenuObjectRefPath);
            Assert.IsNotNull(menu, $"Generated menu missing at '{ASMLiteAssetPaths.Menu}'.");
            Assert.IsNotNull(menu.controls, "Generated root menu controls must not be null.");
            Assert.IsNotEmpty(menu.controls, "Generated root menu should contain the ASM-Lite wrapper control.");
            return menu;
        }

        private static AnimatorController LoadGeneratedFxControllerOrFail(ASMLiteComponent component)
        {
            var controller = ASMLiteTestFixtures.ReadGeneratedAsset<AnimatorController>(component,
                ASMLiteDriftProbe.ControllerObjectRefPath);
            Assert.IsNotNull(controller, $"Generated FX controller missing at '{ASMLiteAssetPaths.FXController}'.");
            return controller;
        }

        private static void AssertSlotMenuEncoding(
            VRCExpressionsMenu presetsMenu,
            int slot,
            float expectedSave,
            float expectedLoad,
            float expectedClear)
        {
            var slotControl = presetsMenu.controls[slot - 1];
            Assert.IsNotNull(slotControl, $"Generated presets menu should contain a slot control for slot {slot}.");
            Assert.IsNotNull(slotControl.subMenu, $"Generated slot control for slot {slot} should point at a slot submenu.");

            var slotMenu = slotControl.subMenu;
            Assert.AreEqual(3, slotMenu.controls.Count,
                $"Generated slot submenu for slot {slot} should expose Save, Load, and Clear actions.");

            var saveControl = slotMenu.controls[0];
            var loadControl = slotMenu.controls[1];
            var clearControl = slotMenu.controls[2];

            Assert.AreEqual(VRCExpressionsMenu.Control.ControlType.SubMenu, saveControl.type,
                $"Generated Save control for slot {slot} should remain a confirmation submenu.");
            Assert.AreEqual(VRCExpressionsMenu.Control.ControlType.Button, loadControl.type,
                $"Generated Load control for slot {slot} should remain a direct trigger button.");
            Assert.AreEqual(VRCExpressionsMenu.Control.ControlType.SubMenu, clearControl.type,
                $"Generated Clear control for slot {slot} should remain a confirmation submenu.");

            Assert.AreEqual(expectedSave, saveControl.subMenu.controls[0].value,
                $"Generated Save confirm button for slot {slot} should use the expected encoded control value.");
            Assert.AreEqual(expectedLoad, loadControl.value,
                $"Generated Load button for slot {slot} should use the expected encoded control value.");
            Assert.AreEqual(expectedClear, clearControl.subMenu.controls[0].value,
                $"Generated Clear confirm button for slot {slot} should use the expected encoded control value.");
        }

        private static AnimatorControllerLayer FindSlotLayer(AnimatorController controller, int slot)
        {
            var layer = controller.layers.FirstOrDefault(l => l.name == $"ASMLite_Slot{slot}");
            Assert.IsNotNull(layer.stateMachine, $"Generated FX controller should contain layer ASMLite_Slot{slot}.");
            return layer;
        }

        private static AnimatorState FindState(AnimatorStateMachine stateMachine, string stateName)
        {
            return stateMachine.states
                .Select(child => child.state)
                .FirstOrDefault(state => state != null && state.name == stateName);
        }

        private static void AssertLayerTransitionEncoding(
            AnimatorController controller,
            int slot,
            float expectedSave,
            float expectedLoad,
            float expectedClear)
        {
            var layer = FindSlotLayer(controller, slot);
            var idleState = FindState(layer.stateMachine, "Idle");
            var saveState = FindState(layer.stateMachine, $"SaveSlot{slot}");
            var loadState = FindState(layer.stateMachine, $"LoadSlot{slot}");
            var clearState = FindState(layer.stateMachine, $"ResetSlot{slot}");

            Assert.IsNotNull(idleState, $"Generated FX slot layer {slot} should contain an Idle state.");
            Assert.IsNotNull(saveState, $"Generated FX slot layer {slot} should contain a SaveSlot{slot} state.");
            Assert.IsNotNull(loadState, $"Generated FX slot layer {slot} should contain a LoadSlot{slot} state.");
            Assert.IsNotNull(clearState, $"Generated FX slot layer {slot} should contain a ResetSlot{slot} state.");

            AssertTransitionCondition(idleState, saveState, expectedSave, slot, "Save");
            AssertTransitionCondition(idleState, loadState, expectedLoad, slot, "Load");
            AssertTransitionCondition(idleState, clearState, expectedClear, slot, "Clear");
        }

        private static void AssertTransitionCondition(
            AnimatorState sourceState,
            AnimatorState destinationState,
            float expectedValue,
            int slot,
            string actionLabel)
        {
            var transition = sourceState.transitions.FirstOrDefault(t => t.destinationState == destinationState);
            Assert.IsNotNull(transition,
                $"Generated Idle state for slot {slot} should transition to {destinationState.name} for the {actionLabel} action.");
            Assert.AreEqual(1, transition.conditions.Length,
                $"Generated {actionLabel} transition for slot {slot} should use exactly one control-parameter condition.");
            Assert.AreEqual(ASMLiteBuilder.CtrlParam, transition.conditions[0].parameter,
                $"Generated {actionLabel} transition for slot {slot} should use the shared ASM-Lite control parameter.");
            Assert.AreEqual(AnimatorConditionMode.Equals, transition.conditions[0].mode,
                $"Generated {actionLabel} transition for slot {slot} should use an Equals condition.");
            Assert.AreEqual(expectedValue, transition.conditions[0].threshold,
                $"Generated {actionLabel} transition for slot {slot} should use the expected encoded control value.");
        }
    }
}
