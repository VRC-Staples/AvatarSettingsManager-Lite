using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using ASMLite.Editor;

namespace ASMLite.Tests.Editor
{
    public abstract class ASMLitePackageOutputIsolationIntegrationTestBase
    {
        protected AsmLiteTestContext _ctx;
        private ASMLitePackageGeneratedOutputSnapshot _packageOutputSnapshot;

        [SetUp]
        public void SetUp()
        {
            _packageOutputSnapshot = ASMLitePackageGeneratedOutputSnapshot.Capture();
            _ctx = ASMLiteTestFixtures.CreateTestAvatar();
            Assert.IsNotNull(_ctx, "Package output isolation fixture setup should create a test context.");
            Assert.IsNotNull(_ctx.AvDesc, "Package output isolation fixture setup should create an avatar descriptor.");
        }

        [TearDown]
        public void TearDown()
        {
            try
            {
                _packageOutputSnapshot?.Restore();
            }
            finally
            {
                _packageOutputSnapshot = null;
                ASMLiteTestFixtures.TearDownTestAvatar(_ctx?.AvatarGo);
                _ctx = null;
            }
        }

        protected void PreparePackageManagedAvatarForVendorize(string aid)
        {
            if (_ctx.Comp != null)
                UnityEngine.Object.DestroyImmediate(_ctx.Comp.gameObject);
            _ctx.Comp = null;

            var window = ScriptableObject.CreateInstance<ASMLiteWindow>();
            try
            {
                window.SelectAvatarForAutomation(_ctx.AvDesc);
                window.AddPrefabForAutomation();
                _ctx.Comp = _ctx.AvDesc.GetComponentInChildren<ASMLiteComponent>(true);
                Assert.IsNotNull(_ctx.Comp,
                    $"{aid}: setup should attach a package-managed ASM-Lite component before vendorize.");

                ASMLiteTestFixtures.AddExpressionParam(_ctx, aid + "_BaselineParam", VRCExpressionParameters.ValueType.Int);
                _ctx.Comp.useCustomInstallPath = true;
                _ctx.Comp.customInstallPath = "Tools/" + aid;
                EditorUtility.SetDirty(_ctx.Comp);
                AssetDatabase.SaveAssets();
                window.SelectAvatarForAutomation(_ctx.AvDesc);
                int buildResult = ASMLiteBuilder.Build(_ctx.Comp);
                Assert.GreaterOrEqual(buildResult, 0,
                    $"{aid}: setup package-generated asset build should succeed before vendorize.");
                AssignPackageGeneratedAssetsToDescriptor(aid);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
            }

            Assert.AreEqual(ASMLiteInstallationState.PackageManaged, ASMLiteWindow.GetAsmLiteToolState(_ctx.AvDesc, _ctx.Comp),
                $"{aid}: setup should leave the avatar in PackageManaged state before vendorize.");
            AssertDescriptorGeneratedAssetReferencesUnderPrefix(ASMLiteAssetPaths.GeneratedDir,
                $"{aid}: setup should leave descriptor references on package generated assets before vendorize.");
            AssertLiveFullControllerReferencesUnderPrefix(ASMLiteAssetPaths.ResolveGeneratedDirectory(_ctx.Comp),
                $"{aid}: setup should leave live FullController references on the avatar-owned working graph before vendorize.");
        }

        protected void MutateGeneratedInputsBeforeVendorize(string paramName)
        {
            ASMLiteTestFixtures.AddExpressionParam(_ctx, paramName, VRCExpressionParameters.ValueType.Float, 0.5f);
            _ctx.Comp.slotCount = Math.Max(_ctx.Comp.slotCount + 1, 2);
            EditorUtility.SetDirty(_ctx.Comp);
            AssetDatabase.SaveAssets();
        }

        protected void AssignPackageGeneratedAssetsToDescriptor(string aid)
        {
            var expressionParameters = AssetDatabase.LoadAssetAtPath<VRCExpressionParameters>(ASMLiteAssetPaths.ExprParams);
            var expressionsMenu = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(ASMLiteAssetPaths.Menu);
            var fxController = AssetDatabase.LoadAssetAtPath<AnimatorController>(ASMLiteAssetPaths.FXController);
            Assert.IsNotNull(expressionParameters,
                aid + ": setup should load package-generated expression parameters.");
            Assert.IsNotNull(expressionsMenu,
                aid + ": setup should load package-generated expressions menu.");
            Assert.IsNotNull(fxController,
                aid + ": setup should load package-generated FX controller.");

            int fxIndex = FindFxLayerIndex(_ctx.AvDesc);
            Assert.GreaterOrEqual(fxIndex, 0,
                aid + ": setup should find the FX layer before assigning package-generated outputs.");
            var fxLayer = _ctx.AvDesc.baseAnimationLayers[fxIndex];
            fxLayer.animatorController = fxController;
            _ctx.AvDesc.baseAnimationLayers[fxIndex] = fxLayer;
            _ctx.AvDesc.expressionParameters = expressionParameters;
            _ctx.AvDesc.expressionsMenu = expressionsMenu;
            EditorUtility.SetDirty(_ctx.AvDesc);
            AssetDatabase.SaveAssets();
        }

        protected void AddLegacyGeneratedRemnantsToPackageManagedGeneratedOutputs(string aid)
        {
            int fxIndex = FindFxLayerIndex(_ctx.AvDesc);
            Assert.GreaterOrEqual(fxIndex, 0,
                aid + ": setup should find the package-managed FX layer before seeding legacy generated remnants.");
            var ctrl = _ctx.AvDesc.baseAnimationLayers[fxIndex].animatorController as AnimatorController;
            Assert.IsNotNull(ctrl,
                aid + ": setup should resolve the package-managed FX controller before seeding legacy generated remnants.");

            ctrl.AddLayer(new AnimatorControllerLayer
            {
                name = "ASMLite_LegacyPrePrepLayer_" + aid,
                defaultWeight = 1f,
                stateMachine = new AnimatorStateMachine { name = "ASMLite_LegacyPrePrepStateMachine_" + aid }
            });
            ctrl.AddParameter("ASMLite_LegacyPrePrepParam_" + aid, AnimatorControllerParameterType.Float);
            EditorUtility.SetDirty(ctrl);

            var expressionParameters = _ctx.AvDesc.expressionParameters;
            Assert.IsNotNull(expressionParameters,
                aid + ": setup should resolve package-managed expression parameters before seeding legacy generated remnants.");
            var existingParameters = expressionParameters.parameters ?? Array.Empty<VRCExpressionParameters.Parameter>();
            var updatedParameters = new VRCExpressionParameters.Parameter[existingParameters.Length + 1];
            existingParameters.CopyTo(updatedParameters, 0);
            updatedParameters[existingParameters.Length] = new VRCExpressionParameters.Parameter
            {
                name = "ASMLite_LegacyPrePrepExpr_" + aid,
                valueType = VRCExpressionParameters.ValueType.Float,
                defaultValue = 0.25f,
                saved = true,
                networkSynced = true,
            };
            expressionParameters.parameters = updatedParameters;
            EditorUtility.SetDirty(expressionParameters);

            Assert.IsNotNull(_ctx.AvDesc.expressionsMenu,
                aid + ": setup should resolve the package-managed expressions menu before seeding legacy generated remnants.");
            _ctx.AvDesc.expressionsMenu.controls.Add(new VRCExpressionsMenu.Control
            {
                name = ASMLiteBuilder.DefaultRootControlName,
                type = VRCExpressionsMenu.Control.ControlType.SubMenu,
            });
            EditorUtility.SetDirty(_ctx.AvDesc.expressionsMenu);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        protected static int FindFxLayerIndex(VRCAvatarDescriptor avatar)
        {
            if (avatar == null || avatar.baseAnimationLayers == null)
                return -1;

            for (int i = 0; i < avatar.baseAnimationLayers.Length; i++)
            {
                if (avatar.baseAnimationLayers[i].type == VRCAvatarDescriptor.AnimLayerType.FX)
                    return i;
            }

            return -1;
        }

        protected void AssertDescriptorGeneratedAssetReferencesUnderPrefix(string expectedPrefix, string assertionMessage)
        {
            string normalizedPrefix = NormalizeAssetPath(expectedPrefix);
            Assert.IsNotNull(_ctx.AvDesc.expressionParameters,
                assertionMessage + " Expected expression parameters to be assigned.");
            Assert.IsNotNull(_ctx.AvDesc.expressionsMenu,
                assertionMessage + " Expected expressions menu to be assigned.");

            int fxIndex = FindFxLayerIndex(_ctx.AvDesc);
            Assert.GreaterOrEqual(fxIndex, 0,
                assertionMessage + " Expected an FX layer on the avatar descriptor.");
            Assert.IsNotNull(_ctx.AvDesc.baseAnimationLayers[fxIndex].animatorController,
                assertionMessage + " Expected an FX controller to be assigned.");

            AssertPathStartsWith(AssetDatabase.GetAssetPath(_ctx.AvDesc.expressionParameters), normalizedPrefix,
                assertionMessage + " Expression parameters should point at the expected generated-assets prefix.");
            AssertPathStartsWith(AssetDatabase.GetAssetPath(_ctx.AvDesc.expressionsMenu), normalizedPrefix,
                assertionMessage + " Expressions menu should point at the expected generated-assets prefix.");
            AssertPathStartsWith(AssetDatabase.GetAssetPath(_ctx.AvDesc.baseAnimationLayers[fxIndex].animatorController), normalizedPrefix,
                assertionMessage + " FX controller should point at the expected generated-assets prefix.");
        }

        protected void AssertLiveFullControllerReferencesUnderPrefix(string expectedPrefix, string assertionMessage)
        {
            var vf = ASMLiteTestFixtures.FindLiveVrcFuryComponent(_ctx.Comp != null ? _ctx.Comp.gameObject : null);
            Assert.IsNotNull(vf,
                assertionMessage + " Expected a live FullController component on the ASM-Lite object.");

            string normalizedPrefix = NormalizeAssetPath(expectedPrefix);
            var controllerReference = ASMLiteTestFixtures.ReadSerializedObjectReference(vf, ASMLiteDriftProbe.ControllerObjectRefPath);
            var menuReference = ASMLiteTestFixtures.ReadSerializedObjectReference(vf, ASMLiteDriftProbe.MenuObjectRefPath);
            var parametersReference = ASMLiteTestFixtures.ReadSerializedObjectReferenceFromAnyPath(
                vf,
                ASMLiteDriftProbe.ParametersObjectRefPath,
                ASMLiteDriftProbe.ParameterObjectRefPath,
                ASMLiteDriftProbe.ParameterLegacyObjectRefPath);

            Assert.IsTrue(controllerReference.HasReference,
                assertionMessage + " Expected a populated FullController FX controller reference.");
            Assert.IsTrue(menuReference.HasReference,
                assertionMessage + " Expected a populated FullController menu reference.");
            Assert.IsTrue(parametersReference.HasReference,
                assertionMessage + " Expected a populated FullController parameter reference.");
            AssertPathStartsWith(controllerReference.AssetPath, normalizedPrefix,
                assertionMessage + " FullController FX controller should point at the expected generated-assets prefix.");
            AssertPathStartsWith(menuReference.AssetPath, normalizedPrefix,
                assertionMessage + " FullController menu should point at the expected generated-assets prefix.");
            AssertPathStartsWith(parametersReference.AssetPath, normalizedPrefix,
                assertionMessage + " FullController parameters should point at the expected generated-assets prefix.");
        }

        protected static void AssertPathStartsWith(string assetPath, string expectedPrefix, string assertionMessage)
        {
            Assert.IsTrue(ASMLiteGeneratedOwnershipPolicy.PathStartsWith(NormalizeAssetPath(assetPath), expectedPrefix),
                assertionMessage + $" Expected prefix '{expectedPrefix}', actual path '{assetPath}'.");
        }

        protected static string NormalizeAssetPath(string assetPath)
        {
            return (assetPath ?? string.Empty).Replace('\\', '/').TrimEnd('/');
        }

        protected sealed class PackageOutputBytesSnapshot
        {
            private readonly Dictionary<string, byte[]> _files;

            private PackageOutputBytesSnapshot(Dictionary<string, byte[]> files)
            {
                _files = files;
            }

            internal static PackageOutputBytesSnapshot Capture()
            {
                var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                CaptureAssetPath(ASMLiteAssetPaths.GeneratedDir, files);
                CaptureAssetPath(ASMLiteAssetPaths.GeneratedDir + ".meta", files);
                CaptureAssetPath(ASMLiteAssetPaths.Prefab, files);
                CaptureAssetPath(ASMLiteAssetPaths.Prefab + ".meta", files);
                Assert.Greater(files.Count, 0,
                    "PackageOutputBytesSnapshot: expected protected package outputs to exist before capturing baseline bytes.");
                return new PackageOutputBytesSnapshot(files);
            }

            internal void AssertMatches(string aid)
            {
                var actual = Capture()._files;
                CollectionAssert.AreEquivalent(_files.Keys, actual.Keys,
                    $"{aid}: protected package output file set should match the captured baseline after vendorize.");

                foreach (var pair in _files.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    CollectionAssert.AreEqual(pair.Value, actual[pair.Key],
                        $"{aid}: protected package output bytes should match baseline for '{pair.Key}'.");
                }
            }

            private static void CaptureAssetPath(string assetPath, Dictionary<string, byte[]> files)
            {
                string fullPath = ToFullPath(assetPath);
                if (Directory.Exists(fullPath))
                {
                    foreach (string filePath in Directory.GetFiles(fullPath, "*", SearchOption.AllDirectories))
                        files[ToAssetKey(filePath)] = File.ReadAllBytes(filePath);
                    return;
                }

                if (File.Exists(fullPath))
                    files[ToAssetKey(fullPath)] = File.ReadAllBytes(fullPath);
            }

            private static string ToAssetKey(string fullPath)
            {
                return Path.GetFullPath(fullPath).Replace('\\', '/');
            }

            internal static string ToFullPath(string assetPath)
            {
                var packageInfo = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(assetPath);
                if (packageInfo != null && !string.IsNullOrWhiteSpace(packageInfo.resolvedPath))
                {
                    string packagePrefix = $"Packages/{packageInfo.name}/";
                    if (assetPath.StartsWith(packagePrefix, StringComparison.Ordinal))
                    {
                        string relativePath = assetPath.Substring(packagePrefix.Length).Replace('/', Path.DirectorySeparatorChar);
                        return Path.GetFullPath(Path.Combine(packageInfo.resolvedPath, relativePath));
                    }
                }

                return Path.GetFullPath(assetPath.Replace('/', Path.DirectorySeparatorChar));
            }
        }
    }
}
