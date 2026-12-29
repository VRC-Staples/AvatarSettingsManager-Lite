using NUnit.Framework;
using System.Linq;
using UnityEditor;
using UnityEngine;
using ASMLite.Editor;

namespace VF.Model
{
    // Test-local stub that intentionally matches migration predicate full name.
    // Shared across tests that need VF.Model.VRCFury without hard dependency on VRCFury internals.
    internal class VRCFury : MonoBehaviour
    {
        [SerializeReference] public object content;
        [SerializeReference] public object[] features;
        public string untouchedMarker = "keep";
    }
}

namespace ASMLite.Tests.Editor
{
    /// <summary>
    /// Stale delivery cleanup must preserve VRCFury features not proven to be duplicate ASM-Lite registrations.
    /// </summary>
    [TestFixture]
    [Category("Headless")]
    [Category("Integration")]
    public class ASMLiteMigrationTests
    {
        private const string SuiteName = nameof(ASMLiteMigrationTests);
        private static ASMLiteGeneratedAssetTestIsolation.GeneratedAssetsSnapshot s_classGeneratedAssetsBaseline;
        private ASMLiteGeneratedAssetTestIsolation.GeneratedAssetsSnapshot _testGeneratedAssetsBaseline;
        private ASMLiteGeneratedAssetTestIsolation.SourceAssetsSnapshot _sourceMigrationAssetsBaseline;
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
            ASMLiteTestFixtures.ResetGeneratedExprParams();
            _testGeneratedAssetsBaseline = ASMLiteGeneratedAssetTestIsolation.CaptureGeneratedAssets(SuiteName);
            _sourceMigrationAssetsBaseline = ASMLiteGeneratedAssetTestIsolation.CaptureSourceAssets(
                SuiteName,
                SourceMigrationFixturePaths());
            _ctx = ASMLiteTestFixtures.CreateTestAvatar();
            Assert.IsNotNull(_ctx, "fixture creation returned null context.");
            Assert.IsNotNull(_ctx.Comp, "fixture did not create ASMLiteComponent.");
            Assert.IsNotNull(_ctx.AvDesc, "fixture did not create VRCAvatarDescriptor.");
        }

        [TearDown]
        public void TearDown()
        {
            try
            {
                ASMLiteTestFixtures.TearDownTestAvatar(_ctx?.AvatarGo);
                // Restoring first would hide writes to the shipped prefab or its metadata.
                _sourceMigrationAssetsBaseline?.AssertUnchanged(SuiteName);
            }
            finally
            {
                _sourceMigrationAssetsBaseline?.Restore();
                (_testGeneratedAssetsBaseline ?? s_classGeneratedAssetsBaseline)?.Restore();
                ASMLiteGeneratedAssetTestIsolation.DeleteTempFolder();
                _testGeneratedAssetsBaseline = null;
                _sourceMigrationAssetsBaseline = null;
                _ctx = null;
            }
        }

        private static string[] SourceMigrationFixturePaths()
            => new[]
            {
                ASMLiteAssetPaths.Prefab,
            };

        private VF.Model.VRCFury AddFullController(Object fx, Object menu, Object parameters, string prefix = "")
        {
            var vf = _ctx.Comp.gameObject.AddComponent<VF.Model.VRCFury>();
            vf.content = new VF.Model.Feature.FullController
            {
                controllers = new[] { new VF.Model.Feature.ControllerEntry { type = 5, controller = new VF.Model.Feature.ObjectRef { objRef = fx } } },
                menus = new[] { new VF.Model.Feature.MenuEntry { prefix = prefix, menu = new VF.Model.Feature.ObjectRef { objRef = menu } } },
                prms = new[] { new VF.Model.Feature.ParameterEntry { parameters = new VF.Model.Feature.ObjectRef { objRef = parameters } } },
                controller = new VF.Model.Feature.ObjectRef { objRef = fx },
                menu = new VF.Model.Feature.ObjectRef { objRef = menu },
                parameters = new VF.Model.Feature.ObjectRef { objRef = parameters },
            };
            return vf;
        }

        private VF.Model.VRCFury AddOwnedFullController(string prefix = "")
            => AddFullController(
                AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>(ASMLiteAssetPaths.FXController),
                AssetDatabase.LoadAssetAtPath<VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu>(ASMLiteAssetPaths.Menu),
                AssetDatabase.LoadAssetAtPath<VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters>(ASMLiteAssetPaths.ExprParams),
                prefix);

        private VF.Model.VRCFury AddMoveMenu()
        {
            var vf = _ctx.Comp.gameObject.AddComponent<VF.Model.VRCFury>();
            vf.content = new VF.Model.Feature.MoveMenuItem { fromPath = "User Menu", toPath = "Tools/User Menu" };
            return vf;
        }

        private static void AddAvatarParam(AsmLiteTestContext ctx, string name, VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.ValueType type, float defaultValue = 0f)
        {
            var existing = ctx.ParamsAsset.parameters ?? new VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.Parameter[0];
            var updated = new VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.Parameter[existing.Length + 1];
            existing.CopyTo(updated, 0);
            updated[existing.Length] = new VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.Parameter
            {
                name = name,
                valueType = type,
                defaultValue = defaultValue,
                saved = true,
                networkSynced = true,
            };
            ctx.ParamsAsset.parameters = updated;
            UnityEditor.EditorUtility.SetDirty(ctx.ParamsAsset);
            UnityEditor.AssetDatabase.SaveAssets();
        }

        private static void AddUserOwnedArtifacts(AsmLiteTestContext ctx)
        {
            ctx.Ctrl.AddLayer(new UnityEditor.Animations.AnimatorControllerLayer
            {
                name = "User_CustomLayer",
                defaultWeight = 1f,
                stateMachine = new UnityEditor.Animations.AnimatorStateMachine { name = "UserStateMachine" }
            });
            ctx.Ctrl.AddParameter("User_CustomParam", UnityEngine.AnimatorControllerParameterType.Float);

            var existingExpr = ctx.AvDesc.expressionParameters.parameters ?? new VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.Parameter[0];
            var mergedExpr = new VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.Parameter[existingExpr.Length + 1];
            existingExpr.CopyTo(mergedExpr, 0);
            mergedExpr[existingExpr.Length] = new VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.Parameter
            {
                name = "UserExprParam",
                valueType = VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.ValueType.Float,
                defaultValue = 0.5f,
                saved = true,
                networkSynced = true,
            };
            ctx.AvDesc.expressionParameters.parameters = mergedExpr;
            ctx.AvDesc.expressionsMenu.controls.Add(new VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu.Control
            {
                name = "User Control",
                type = VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu.Control.ControlType.Button,
            });

            UnityEditor.EditorUtility.SetDirty(ctx.Ctrl);
            UnityEditor.EditorUtility.SetDirty(ctx.AvDesc.expressionParameters);
            UnityEditor.EditorUtility.SetDirty(ctx.AvDesc.expressionsMenu);
            UnityEditor.AssetDatabase.SaveAssets();
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Migration_CollapsesEquivalentOwnedFullControllers_PreservingUnrelatedFeatures(bool unrelatedFirst)
        {
            var before = unrelatedFirst ? AddMoveMenu() : null;
            var owned = AddOwnedFullController();
            var duplicate = AddOwnedFullController();
            var moveMenu = unrelatedFirst ? before : AddMoveMenu();
            var foreign = AddFullController(_ctx.Ctrl, _ctx.MenuAsset, _ctx.ParamsAsset);
            var collider = _ctx.Comp.gameObject.AddComponent<BoxCollider>();
            string authoredMove = EditorJsonUtility.ToJson(moveMenu);
            string authoredController = EditorJsonUtility.ToJson(foreign);

            Assert.AreEqual(1, ASMLiteBuilder.MigrateStaleVRCFuryComponentsWithReport(_ctx.Comp));
            Assert.IsTrue(duplicate == null, "Only the equivalent owned registration should be destroyed.");
            CollectionAssert.AreEquivalent(new[] { owned, moveMenu, foreign }, _ctx.Comp.GetComponents<VF.Model.VRCFury>());
            Assert.AreSame(collider, _ctx.Comp.GetComponent<BoxCollider>());
            Assert.AreEqual(authoredMove, EditorJsonUtility.ToJson(moveMenu));
            Assert.AreEqual(authoredController, EditorJsonUtility.ToJson(foreign));
            Assert.AreEqual(0, ASMLiteBuilder.MigrateStaleVRCFuryComponentsWithReport(_ctx.Comp));
        }

        [Test]
        public void Migration_PreservesFullControllersWithDistinctPayloadsOrUnprovenBindings()
        {
            var owned = AddOwnedFullController();
            var differentPrefix = AddOwnedFullController("User Tools");
            var legacyFeatures = AddOwnedFullController();
            legacyFeatures.features = new object[] { new VF.Model.Feature.MoveMenuItem { fromPath = "User", toPath = "Tools/User" } };
            var extraMenu = AddOwnedFullController();
            var content = (VF.Model.Feature.FullController)extraMenu.content;
            content.menus = new[] { content.menus[0], new VF.Model.Feature.MenuEntry { menu = new VF.Model.Feature.ObjectRef { objRef = _ctx.MenuAsset } } };
            // A complete registration with canonical filenames is not proof of ownership.
            Object CopyOutsideOwnedGraph(string template)
            {
                string path = ASMLiteAssetPaths.InGeneratedDirectory(ASMLiteTestFixtures.TempDir, template);
                Assert.IsTrue(AssetDatabase.CopyAsset(template, path));
                var asset = AssetDatabase.LoadMainAssetAtPath(path);
                Assert.IsNotNull(asset);
                return asset;
            }

            var fx = CopyOutsideOwnedGraph(ASMLiteAssetPaths.FXController);
            var menu = CopyOutsideOwnedGraph(ASMLiteAssetPaths.Menu);
            var parameters = CopyOutsideOwnedGraph(ASMLiteAssetPaths.ExprParams);
            var foreign = AddFullController(fx, menu, parameters);
            var foreignDuplicate = AddFullController(fx, menu, parameters);

            Assert.AreEqual(0, ASMLiteBuilder.MigrateStaleVRCFuryComponentsWithReport(_ctx.Comp));
            CollectionAssert.AreEquivalent(new[] { owned, differentPrefix, legacyFeatures, extraMenu, foreign, foreignDuplicate },
                _ctx.Comp.GetComponents<VF.Model.VRCFury>());
        }

        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(false, false)]
        public void LiveRefresh_PreservesAuthoredFeatureRegardlessOfComponentOrder(bool unrelatedFirst, bool authoredMoveMenu)
        {
            var host = _ctx.Comp.gameObject;
            var vfType = ASMLiteFullControllerWiring.FindTypeByFullName("VF.Model.VRCFury");
            MonoBehaviour AddAuthoredFeature()
            {
                var feature = (MonoBehaviour)host.AddComponent(vfType);
                using var data = new SerializedObject(feature);
                var featureType = ASMLiteFullControllerWiring.FindTypeByFullName(
                    authoredMoveMenu ? "VF.Model.Feature.MoveMenuItem" : "VF.Model.Feature.FullController");
                data.FindProperty("content").managedReferenceValue = System.Activator.CreateInstance(featureType, true);
                if (authoredMoveMenu)
                {
                    data.FindProperty("content.fromPath").stringValue = "User Menu";
                    data.FindProperty("content.toPath").stringValue = "Tools/User Menu";
                }
                else
                {
                    data.FindProperty(ASMLiteDriftProbe.ControllersArrayPath).arraySize = 1;
                    data.FindProperty(ASMLiteDriftProbe.ControllerTypePath).intValue = 5;
                    data.FindProperty(ASMLiteDriftProbe.ControllerObjectRefPath).objectReferenceValue = _ctx.Ctrl;
                    data.FindProperty(ASMLiteDriftProbe.ControllerMirrorPath).objectReferenceValue = _ctx.Ctrl;
                }
                data.ApplyModifiedPropertiesWithoutUndo();
                return feature;
            }

            var authored = unrelatedFirst ? AddAuthoredFeature() : null;
            var setup = ASMLiteFullControllerWiring.TryRefreshLiveFullControllerWiringWithDiagnostics(host, _ctx.Comp, "Mixed host setup");
            Assert.IsTrue(setup.Success, setup.ToLogString());
            var delivery = ASMLiteFullControllerWiring.FindLiveVrcFuryComponent(host);
            Assert.IsNotNull(delivery);
            if (!unrelatedFirst)
                authored = AddAuthoredFeature();
            string baseline = EditorJsonUtility.ToJson(authored);
            using (var data = new SerializedObject(delivery))
            {
                data.FindProperty(ASMLiteDriftProbe.MenuPrefixPath).stringValue = "Stale";
                data.ApplyModifiedPropertiesWithoutUndo();
            }

            var refresh = ASMLiteFullControllerWiring.TryRefreshLiveFullControllerWiringWithDiagnostics(host, _ctx.Comp, "Mixed host refresh");
            Assert.IsTrue(refresh.Success, refresh.ToLogString());
            Assert.AreSame(delivery, ASMLiteFullControllerWiring.FindLiveVrcFuryComponent(host));
            Assert.AreEqual(string.Empty, ASMLiteTestFixtures.ReadSerializedMenuPrefix(delivery));
            Assert.AreEqual(baseline, EditorJsonUtility.ToJson(authored));
            CollectionAssert.AreEquivalent(new[] { delivery, authored }, host.GetComponents(vfType));
        }

        // ── Rebuild prep selective cleanup

        [Test, Category("Integration")]
        public void RebuildPrep_MixedLegacyState_RemovesOnlyObsoleteArtifacts()
        {
            var authoredMove = AddMoveMenu();
            var owned = AddOwnedFullController();
            var stale = AddOwnedFullController();

            _ctx.Ctrl.AddLayer(new UnityEditor.Animations.AnimatorControllerLayer
            {
                name = "ASMLite_LegacyInjected",
                defaultWeight = 1f,
                stateMachine = new UnityEditor.Animations.AnimatorStateMachine { name = "LegacySM" }
            });
            _ctx.Ctrl.AddLayer(new UnityEditor.Animations.AnimatorControllerLayer
            {
                name = "User_CustomLayer",
                defaultWeight = 1f,
                stateMachine = new UnityEditor.Animations.AnimatorStateMachine { name = "UserSM" }
            });
            _ctx.Ctrl.AddParameter("ASMLite_Ctrl", UnityEngine.AnimatorControllerParameterType.Int);
            _ctx.Ctrl.AddParameter("ASMLite_Bak_S1_Legacy", UnityEngine.AnimatorControllerParameterType.Float);
            _ctx.Ctrl.AddParameter("User_CustomParam", UnityEngine.AnimatorControllerParameterType.Float);

            _ctx.AvDesc.expressionParameters.parameters = new[]
            {
                new VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.Parameter
                {
                    name = "ASMLite_Ctrl",
                    valueType = VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.ValueType.Int,
                    saved = false,
                    networkSynced = false,
                },
                new VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.Parameter
                {
                    name = "ASMLite_Bak_S1_Legacy",
                    valueType = VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.ValueType.Float,
                    saved = true,
                    networkSynced = false,
                },
                new VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.Parameter
                {
                    name = "UserExprParam",
                    valueType = VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.ValueType.Float,
                    defaultValue = 0.5f,
                    saved = true,
                    networkSynced = true,
                }
            };

            var legacyPresets = UnityEditor.AssetDatabase.LoadAssetAtPath<VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu>(
                ASMLiteAssetPaths.GeneratedDir + "/ASMLite_Presets_Menu.asset");
            Assert.IsNotNull(legacyPresets, "Selective cleanup setup requires the package-owned presets menu marker.");
            _ctx.AvDesc.expressionsMenu.controls.Add(new VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu.Control
            {
                name = "Settings Manager",
                type = VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu.Control.ControlType.SubMenu,
                subMenu = legacyPresets,
            });
            _ctx.AvDesc.expressionsMenu.controls.Add(new VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu.Control
            {
                name = "User Control",
                type = VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu.Control.ControlType.Button,
            });

            var first = ASMLiteBuilder.PrepareRevertedDeliveryRebuild(_ctx.Comp);
            Assert.IsTrue(first.AvatarDescriptorFound, "rebuild prep should find avatar descriptor for fixture avatar.");
            Assert.AreEqual(1, first.StaleVrcFuryRemoved,
                $"rebuild prep should collapse stale VRCFury duplicates down to one removal. removed={first.StaleVrcFuryRemoved}.");
            Assert.IsTrue(stale == null);
            CollectionAssert.AreEquivalent(new[] { authoredMove, owned }, _ctx.Comp.GetComponents<VF.Model.VRCFury>());
            Assert.Greater(first.Cleanup.FxLayersRemoved, 0,
                $"rebuild prep should remove legacy ASMLite FX layers. removed={first.Cleanup.FxLayersRemoved}.");
            Assert.Greater(first.Cleanup.FxParamsRemoved, 0,
                $"rebuild prep should remove legacy ASMLite FX params. removed={first.Cleanup.FxParamsRemoved}.");
            Assert.Greater(first.Cleanup.ExprParamsRemoved, 0,
                $"rebuild prep should remove legacy ASMLite expression params. removed={first.Cleanup.ExprParamsRemoved}.");
            Assert.Greater(first.Cleanup.MenuControlsRemoved, 0,
                $"rebuild prep should remove legacy Settings Manager controls. removed={first.Cleanup.MenuControlsRemoved}.");

            Assert.IsTrue(_ctx.Ctrl.layers.Any(l => l.name == "User_CustomLayer"),
                "rebuild prep must preserve user-owned FX layers.");
            Assert.IsTrue(_ctx.Ctrl.parameters.Any(p => p.name == "User_CustomParam"),
                "rebuild prep must preserve user-owned FX params.");
            Assert.IsTrue(_ctx.AvDesc.expressionParameters.parameters.Any(p => p != null && p.name == "UserExprParam"),
                "rebuild prep must preserve user-owned expression params.");
            Assert.IsTrue(_ctx.AvDesc.expressionsMenu.controls.Any(c => c != null && c.name == "User Control"),
                "rebuild prep must preserve user-owned menu controls.");

            var second = ASMLiteBuilder.PrepareRevertedDeliveryRebuild(_ctx.Comp);
            Assert.AreEqual(0, second.StaleVrcFuryRemoved,
                $"repeated rebuild prep should be a no-op for stale VRCFury removals. removed={second.StaleVrcFuryRemoved}.");
            Assert.AreEqual(0, second.Cleanup.FxLayersRemoved,
                $"repeated rebuild prep should be a no-op for FX layer cleanup. removed={second.Cleanup.FxLayersRemoved}.");
            Assert.AreEqual(0, second.Cleanup.FxParamsRemoved,
                $"repeated rebuild prep should be a no-op for FX parameter cleanup. removed={second.Cleanup.FxParamsRemoved}.");
            Assert.AreEqual(0, second.Cleanup.ExprParamsRemoved,
                $"repeated rebuild prep should be a no-op for expression parameter cleanup. removed={second.Cleanup.ExprParamsRemoved}.");
            Assert.AreEqual(0, second.Cleanup.MenuControlsRemoved,
                $"repeated rebuild prep should be a no-op for menu cleanup. removed={second.Cleanup.MenuControlsRemoved}.");

            var outcome = ASMLiteMigrationContinuityService.CreateOutcomeReport(
                default,
                first,
                default);
            StringAssert.Contains("cleaned ASM-Lite-owned state", outcome.ToCompactSummary(),
                "compact migration outcome reporting should summarize selective cleanup counts in one transport object.");
            StringAssert.Contains("staleVrcFury=1", outcome.ToCompactSummary(),
                "compact migration outcome reporting should include collapsed stale VRCFury counts.");
        }

        [Test, Category("Integration")]
        public void DetachRecoverCycle_PreservesLegacyContinuityAndSelectiveCleanup()
        {
            const string deterministicSource = "ASM_VF_Menu_Cape__TestAvatar_ASMLite";
            const string unmatchedLegacy = "ASMLite_Bak_S1_LegacyBrokered_Menu/Cape";

            AddAvatarParam(_ctx, deterministicSource, VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.ValueType.Float, 0.5f);
            AddUserOwnedArtifacts(_ctx);

            Assert.GreaterOrEqual(ASMLiteBuilder.Build(_ctx.Comp), 0, "Generate an avatar-owned working graph before seeding legacy storage.");
            var generatedExprParams = ASMLiteTestFixtures.ReadGeneratedAsset<VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters>(
                _ctx.Comp, ASMLiteDriftProbe.ParametersObjectRefPath, ASMLiteDriftProbe.ParameterObjectRefPath,
                ASMLiteDriftProbe.ParameterLegacyObjectRefPath);
            StringAssert.EndsWith("/WorkingAssets/ASMLite_Params.asset", AssetDatabase.GetAssetPath(generatedExprParams));
            generatedExprParams.parameters = generatedExprParams.parameters.Concat(new[]
            {
                new VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.Parameter { name = unmatchedLegacy, valueType = VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.ValueType.Float, defaultValue = 0.1f, saved = true, networkSynced = true },
                new VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.Parameter { name = "ASMLite_Bak_S_", valueType = VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.ValueType.Float, defaultValue = 0.2f, saved = true, networkSynced = true },
            }).ToArray();
            UnityEditor.EditorUtility.SetDirty(generatedExprParams);
            UnityEditor.AssetDatabase.SaveAssets();

            var window = ScriptableObject.CreateInstance<ASMLite.Editor.ASMLiteWindow>();
            try
            {
                window.SelectAvatarForAutomation(_ctx.AvDesc);
                window.DetachForAutomation();

                Assert.IsNull(_ctx.AvDesc.GetComponentInChildren<ASMLiteComponent>(true),
                    "setup should leave the avatar detached before recovery.");
                Assert.AreEqual(ASMLiteInstallationState.Detached,
                    ASMLiteWindow.GetAsmLiteToolState(_ctx.AvDesc, null),
                    "setup should classify the avatar as Detached before recovery.");

                window.ReturnToPackageManagedForAutomation();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
            }

            var recovered = _ctx.AvDesc.GetComponentInChildren<ASMLiteComponent>(true);
            Assert.IsNotNull(recovered,
                "detached recovery should reattach ASM-Lite in package-managed mode.");
            Assert.IsTrue(_ctx.Ctrl.layers.Any(l => l.name == "User_CustomLayer"),
                "detached recovery cleanup should preserve user-owned FX layers.");
            Assert.IsTrue(_ctx.Ctrl.parameters.Any(p => p.name == "User_CustomParam"),
                "detached recovery cleanup should preserve user-owned FX parameters.");
            Assert.IsTrue(_ctx.AvDesc.expressionParameters.parameters.Any(p => p != null && p.name == "UserExprParam"),
                "detached recovery cleanup should preserve user-owned expression parameters.");
            Assert.IsTrue(_ctx.AvDesc.expressionsMenu.controls.Any(c => c != null && c.name == "User Control"),
                "detached recovery cleanup should preserve user-owned menu controls.");

            int buildResult = ASMLiteBuilder.Build(recovered);
            Assert.GreaterOrEqual(buildResult, 0,
                $"build should succeed after detach/recover continuity validation. result={buildResult}.");

            generatedExprParams = ASMLiteTestFixtures.ReadGeneratedAsset<VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters>(recovered,
                ASMLiteDriftProbe.ParametersObjectRefPath, ASMLiteDriftProbe.ParameterObjectRefPath,
                ASMLiteDriftProbe.ParameterLegacyObjectRefPath);
            Assert.IsNotNull(generatedExprParams, "generated expression-parameters asset must exist after detach/recover rebuild.");
            Assert.IsTrue(generatedExprParams.parameters.Any(p => p != null && p.name == unmatchedLegacy),
                "unmatched but well-formed legacy backup aliases must remain preserved after detach/recover rebuild.");
            Assert.IsFalse(generatedExprParams.parameters.Any(p => p != null && p.name == "ASMLite_Bak_S_"),
                "malformed legacy backup aliases must remain excluded after detach/recover rebuild.");

            var report = ASMLiteBuilder.GetLatestLegacyAliasContinuityReport();
            Assert.GreaterOrEqual(report.UnmatchedCount, 1,
                "detach/recover rebuild should preserve unmatched legacy continuity reporting.");
        }
    }
}
