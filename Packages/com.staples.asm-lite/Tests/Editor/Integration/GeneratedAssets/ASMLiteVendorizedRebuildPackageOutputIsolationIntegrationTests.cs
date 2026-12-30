using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using ASMLite.Editor;

namespace ASMLite.Tests.Editor
{
    [TestFixture]
    [Category("Headless")]
    [Category("Integration")]
    public class ASMLiteVendorizedRebuildPackageOutputIsolationIntegrationTests : ASMLitePackageOutputIsolationIntegrationTestBase
    {
        [Test]
        public void Rebuild_RollbackFailure_RetainsAndIdentifiesPreviousMirror()
        {
            PreparePackageManagedAvatarForVendorize("RollbackFailure");
            var window = ScriptableObject.CreateInstance<ASMLiteWindow>();
            var errors = new List<string>();
            Application.LogCallback record = (message, stack, type) => errors.Add(message);
            try
            {
                window.SelectAvatarForAutomation(_ctx.AvDesc);
                window.VendorizeForAutomation();
                string previousPath = _ctx.Comp.vendorizedGeneratedAssetsPath;
                string oldGuid = AssetDatabase.AssetPathToGUID(previousPath + "/" + Path.GetFileName(ASMLiteAssetPaths.Menu));
                LogAssert.Expect(LogType.Error, new Regex("Vendorized mirror rollback failed"));
                LogAssert.Expect(LogType.Exception, new Regex("Injected failure before mirror finalization"));
                Application.logMessageReceived += record;
                using (ASMLiteGeneratedAssetMirrorService.PushFailurePointForTesting(
                    ASMLiteGeneratedAssetMirrorTestFailurePoint.BeforeFinalize | ASMLiteGeneratedAssetMirrorTestFailurePoint.DuringMirrorRollback))
                    window.RebuildForAutomation();

                string retainedAsset = AssetDatabase.GUIDToAssetPath(oldGuid);
                StringAssert.Contains("GeneratedAssets__backup__", retainedAsset);
                Assert.IsTrue(File.Exists(Path.GetFullPath(retainedAsset)));
                string backupPath = Path.GetDirectoryName(retainedAsset).Replace('\\', '/');
                Assert.IsTrue(errors.Any(message => message.Contains(backupPath)), "Failure must identify the retained recovery folder.");
                Assert.IsFalse(errors.Any(message => message.Contains("Vendorized payload sync complete")));
                Assert.IsTrue(_ctx.Comp.useVendorizedGeneratedAssets);
                Assert.AreEqual(previousPath, _ctx.Comp.vendorizedGeneratedAssetsPath);
            }
            finally
            {
                Application.logMessageReceived -= record;
                UnityEngine.Object.DestroyImmediate(window);
            }
        }

        [TestCase(true, false)]
        [TestCase(false, false)]
        [TestCase(true, true)]
        [TestCase(false, true)]
        public void Rebuild_Failure_RestoresAssetIdentityAndAllReferences(bool vendorized, bool duringStagedCopy)
        {
            PreparePackageManagedAvatarForVendorize("LateFailure");
            var window = ScriptableObject.CreateInstance<ASMLiteWindow>();
            try
            {
                window.SelectAvatarForAutomation(_ctx.AvDesc);
                if (vendorized)
                    window.VendorizeForAutomation();
                string previousPath = _ctx.Comp.vendorizedGeneratedAssetsPath;
                string assetDir = vendorized ? previousPath : ASMLiteAssetPaths.GeneratedDir;
                var baseline = PackageOutputBytesSnapshot.Capture();
                var oldMenu = _ctx.AvDesc.expressionsMenu;
                var oldParameters = _ctx.AvDesc.expressionParameters;
                var oldFx = _ctx.AvDesc.baseAnimationLayers[FindFxLayerIndex(_ctx.AvDesc)].animatorController;
                var vf = ASMLiteTestFixtures.FindLiveVrcFuryComponent(_ctx.Comp.gameObject);
                Assert.IsNotNull(vf);
                Func<UnityEngine.Object[]> readLiveReferences = () => new[]
                {
                    ASMLiteTestFixtures.ReadSerializedObjectReference(vf, ASMLiteDriftProbe.ControllerObjectRefPath).Reference,
                    ASMLiteTestFixtures.ReadSerializedObjectReference(vf, ASMLiteDriftProbe.MenuObjectRefPath).Reference,
                    ASMLiteTestFixtures.ReadSerializedObjectReferenceFromAnyPath(vf,
                        ASMLiteDriftProbe.ParametersObjectRefPath, ASMLiteDriftProbe.ParameterObjectRefPath,
                        ASMLiteDriftProbe.ParameterLegacyObjectRefPath).Reference,
                };
                var liveReferencesBefore = readLiveReferences();
                Assert.IsTrue(liveReferencesBefore.All(reference => reference != null));
                string menuGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(oldMenu));
                byte[] menuBytes = File.ReadAllBytes(Path.GetFullPath(AssetDatabase.GetAssetPath(oldMenu)));
                MutateGeneratedInputsBeforeVendorize("LateFailure_NewParam");
                if (duringStagedCopy)
                    LogAssert.Expect(LogType.Error, "[ASM-Lite] Vendorized mirror staging threw an exception.");
                LogAssert.Expect(duringStagedCopy ? LogType.Error : LogType.Exception,
                    new Regex(duringStagedCopy ? "Injected exception during staged copy" : "Injected failure before mirror finalization"));
                using (ASMLiteGeneratedAssetMirrorService.PushFailurePointForTesting(duringStagedCopy
                    ? ASMLiteGeneratedAssetMirrorTestFailurePoint.DuringStagedCopy
                    : ASMLiteGeneratedAssetMirrorTestFailurePoint.BeforeFinalize))
                    window.RebuildForAutomation();

                Assert.AreEqual(vendorized, _ctx.Comp.useVendorizedGeneratedAssets);
                Assert.AreEqual(previousPath, _ctx.Comp.vendorizedGeneratedAssetsPath);
                Assert.AreEqual(oldMenu, _ctx.AvDesc.expressionsMenu, "Descriptor must recover original menu identity.");
                Assert.AreEqual(oldParameters, _ctx.AvDesc.expressionParameters);
                Assert.AreEqual(oldFx, _ctx.AvDesc.baseAnimationLayers[FindFxLayerIndex(_ctx.AvDesc)].animatorController);
                AssertDescriptorGeneratedAssetReferencesUnderPrefix(assetDir, "Late rollback");
                CollectionAssert.AreEqual(liveReferencesBefore, readLiveReferences(),
                    "Late rollback must restore the actual pre-action FullController references, including mixed routing.");
                Assert.AreEqual(menuGuid, AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(_ctx.AvDesc.expressionsMenu)));
                CollectionAssert.AreEqual(menuBytes, File.ReadAllBytes(Path.GetFullPath(AssetDatabase.GetAssetPath(_ctx.AvDesc.expressionsMenu))));
                baseline.AssertMatches("Late rollback");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
            }
        }

        [Test]
        public void VendorizedRebuild_RefreshesAvatarLocalGeneratedAssets_AndRestoresPackageOutputs()
        {
            PreparePackageManagedAvatarForVendorize("VendorizedRebuild_RefreshesAvatarLocalGeneratedAssets_AndRestoresPackageOutputs");

            var window = ScriptableObject.CreateInstance<ASMLiteWindow>();
            try
            {
                window.SelectAvatarForAutomation(_ctx.AvDesc);
                window.VendorizeForAutomation();
                _ctx.Comp = _ctx.AvDesc.GetComponentInChildren<ASMLiteComponent>(true);
                Assert.IsNotNull(_ctx.Comp,
                    "VendorizedRebuild_RefreshesAvatarLocalGeneratedAssets_AndRestoresPackageOutputs: vendorize setup should keep the editable component attached.");
                string vendorizedGeneratedAssetsPath = _ctx.Comp.vendorizedGeneratedAssetsPath;
                Assert.IsTrue(AssetDatabase.IsValidFolder(vendorizedGeneratedAssetsPath),
                    "VendorizedRebuild_RefreshesAvatarLocalGeneratedAssets_AndRestoresPackageOutputs: vendorize setup should create the avatar-local generated-assets mirror.");

                var baseline = PackageOutputBytesSnapshot.Capture();
                MutateGeneratedInputsBeforeVendorize("VendorizedRebuild_RefreshesAvatarLocalGeneratedAssets_AndRestoresPackageOutputs_AddedParam");

                window.RebuildForAutomation();

                _ctx.Comp = _ctx.AvDesc.GetComponentInChildren<ASMLiteComponent>(true);
                Assert.IsNotNull(_ctx.Comp,
                    "VendorizedRebuild_RefreshesAvatarLocalGeneratedAssets_AndRestoresPackageOutputs: rebuild should keep the editable component attached.");
                Assert.IsTrue(_ctx.Comp.useVendorizedGeneratedAssets,
                    "VendorizedRebuild_RefreshesAvatarLocalGeneratedAssets_AndRestoresPackageOutputs: rebuild should preserve vendorized generated-assets mode.");
                Assert.AreEqual(vendorizedGeneratedAssetsPath, _ctx.Comp.vendorizedGeneratedAssetsPath,
                    "VendorizedRebuild_RefreshesAvatarLocalGeneratedAssets_AndRestoresPackageOutputs: rebuild should preserve the canonical avatar-local generated-assets path.");
                AssertDescriptorGeneratedAssetReferencesUnderPrefix(vendorizedGeneratedAssetsPath,
                    "VendorizedRebuild_RefreshesAvatarLocalGeneratedAssets_AndRestoresPackageOutputs: descriptor references should stay on avatar-local generated assets.");
                AssertLiveFullControllerReferencesUnderPrefix(vendorizedGeneratedAssetsPath,
                    "VendorizedRebuild_RefreshesAvatarLocalGeneratedAssets_AndRestoresPackageOutputs: live FullController references should stay on avatar-local generated assets.");
                baseline.AssertMatches("VendorizedRebuild_RefreshesAvatarLocalGeneratedAssets_AndRestoresPackageOutputs");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
            }
        }
    }
}
