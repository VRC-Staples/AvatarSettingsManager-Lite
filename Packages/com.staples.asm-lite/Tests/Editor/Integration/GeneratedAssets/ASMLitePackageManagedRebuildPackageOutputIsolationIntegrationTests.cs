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
    public class ASMLitePackageManagedRebuildPackageOutputIsolationIntegrationTests : ASMLitePackageOutputIsolationIntegrationTestBase
    {
        [Test]
        public void PackageManagedRebuild_StagesAvatarLocalGeneratedAssets_AndRestoresPackageOutputs()
        {
            PreparePackageManagedAvatarForVendorize("PackageManagedRebuild_StagesAvatarLocalGeneratedAssets_AndRestoresPackageOutputs");
            var baseline = PackageOutputBytesSnapshot.Capture();
            MutateGeneratedInputsBeforeVendorize("PackageManagedRebuild_StagesAvatarLocalGeneratedAssets_AndRestoresPackageOutputs_AddedParam");

            var window = ScriptableObject.CreateInstance<ASMLiteWindow>();
            try
            {
                window.SelectAvatarForAutomation(_ctx.AvDesc);
                window.RebuildForAutomation();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
            }

            _ctx.Comp = _ctx.AvDesc.GetComponentInChildren<ASMLiteComponent>(true);
            Assert.IsNotNull(_ctx.Comp,
                "PackageManagedRebuild_StagesAvatarLocalGeneratedAssets_AndRestoresPackageOutputs: rebuild should keep the editable ASM-Lite component attached.");
            Assert.IsTrue(_ctx.Comp.useVendorizedGeneratedAssets,
                "PackageManagedRebuild_StagesAvatarLocalGeneratedAssets_AndRestoresPackageOutputs: package-managed direct rebuild should switch the component to avatar-local generated assets after package outputs are restored.");
            Assert.IsTrue(AssetDatabase.IsValidFolder(_ctx.Comp.vendorizedGeneratedAssetsPath),
                "PackageManagedRebuild_StagesAvatarLocalGeneratedAssets_AndRestoresPackageOutputs: rebuild should leave an avatar-local generated-assets mirror.");
            AssertDescriptorGeneratedAssetReferencesUnderPrefix(_ctx.Comp.vendorizedGeneratedAssetsPath,
                "PackageManagedRebuild_StagesAvatarLocalGeneratedAssets_AndRestoresPackageOutputs: descriptor references should point at the avatar-local generated-assets mirror.");
            AssertLiveFullControllerReferencesUnderPrefix(_ctx.Comp.vendorizedGeneratedAssetsPath,
                "PackageManagedRebuild_StagesAvatarLocalGeneratedAssets_AndRestoresPackageOutputs: live FullController references should point at the avatar-local generated-assets mirror.");
            baseline.AssertMatches("PackageManagedRebuild_StagesAvatarLocalGeneratedAssets_AndRestoresPackageOutputs");
        }

        [Test]
        public void PackageManagedRebuild_LegacyGeneratedRemnants_RestoresPrePrepPackageOutputs()
        {
            const string aid = "PackageManagedRebuild_LegacyGeneratedRemnants_RestoresPrePrepPackageOutputs";
            PreparePackageManagedAvatarForVendorize(aid);
            AddLegacyGeneratedRemnantsToPackageManagedGeneratedOutputs(aid);
            var baseline = PackageOutputBytesSnapshot.Capture();
            MutateGeneratedInputsBeforeVendorize(aid + "_AddedParam");

            var window = ScriptableObject.CreateInstance<ASMLiteWindow>();
            try
            {
                window.SelectAvatarForAutomation(_ctx.AvDesc);
                window.RebuildForAutomation();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
            }

            _ctx.Comp = _ctx.AvDesc.GetComponentInChildren<ASMLiteComponent>(true);
            Assert.IsNotNull(_ctx.Comp,
                aid + ": rebuild should keep the editable ASM-Lite component attached.");
            Assert.IsTrue(_ctx.Comp.useVendorizedGeneratedAssets,
                aid + ": package-managed direct rebuild should switch the component to avatar-local generated assets after package outputs are restored.");
            Assert.IsTrue(AssetDatabase.IsValidFolder(_ctx.Comp.vendorizedGeneratedAssetsPath),
                aid + ": rebuild should leave an avatar-local generated-assets mirror.");
            AssertDescriptorGeneratedAssetReferencesUnderPrefix(_ctx.Comp.vendorizedGeneratedAssetsPath,
                aid + ": descriptor references should point at the avatar-local generated-assets mirror.");
            AssertLiveFullControllerReferencesUnderPrefix(_ctx.Comp.vendorizedGeneratedAssetsPath,
                aid + ": live FullController references should point at the avatar-local generated-assets mirror.");
            baseline.AssertMatches(aid);
        }

        [Test]
        public void PackageManagedRebuild_MirrorFailure_RestoresPackageOutputs()
        {
            PreparePackageManagedAvatarForVendorize("PackageManagedRebuild_MirrorFailure_RestoresPackageOutputs");
            var baseline = PackageOutputBytesSnapshot.Capture();
            MutateGeneratedInputsBeforeVendorize("PackageManagedRebuild_MirrorFailure_RestoresPackageOutputs_AddedParam");
            LogAssert.Expect(LogType.Error, new Regex(@"^\[ASM-Lite\] Injected staged-copy failure before vendorized mirror promotion\..*$"));
            LogAssert.Expect(LogType.Error, new Regex(@"^\[ASM-Lite\] BUILD-302: \[ASM-Lite\] Injected staged-copy failure before vendorized mirror promotion\. Context: 'Assets/ASM-Lite/[^']+/GeneratedAssets__stage__[a-f0-9]{8}'\. Remediation: Disable the staged-copy failure injection after validating rollback behavior\.$"));

            var window = ScriptableObject.CreateInstance<ASMLiteWindow>();
            try
            {
                window.SelectAvatarForAutomation(_ctx.AvDesc);
                using (ASMLiteGeneratedAssetMirrorService.PushFailurePointForTesting(ASMLiteGeneratedAssetMirrorTestFailurePoint.AfterStagedCopy))
                    window.RebuildForAutomation();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
            }

            _ctx.Comp = _ctx.AvDesc.GetComponentInChildren<ASMLiteComponent>(true);
            Assert.IsNotNull(_ctx.Comp,
                "PackageManagedRebuild_MirrorFailure_RestoresPackageOutputs: failed rebuild should keep the editable component attached.");
            Assert.IsFalse(_ctx.Comp.useVendorizedGeneratedAssets,
                "PackageManagedRebuild_MirrorFailure_RestoresPackageOutputs: failed mirror staging should not switch the component to vendorized generated-assets mode.");
            AssertDescriptorGeneratedAssetReferencesUnderPrefix(ASMLiteAssetPaths.GeneratedDir,
                "PackageManagedRebuild_MirrorFailure_RestoresPackageOutputs: failed rebuild should leave descriptor references on package-managed generated assets.");
            baseline.AssertMatches("PackageManagedRebuild_MirrorFailure_RestoresPackageOutputs");
        }

        [Test]
        public void PackageManagedRebuild_InvalidDescriptor_WarnsAndRestoresPackageOutputs()
        {
            PreparePackageManagedAvatarForVendorize("PackageManagedRebuild_InvalidDescriptor_WarnsAndRestoresPackageOutputs");
            var baseline = PackageOutputBytesSnapshot.Capture();
            MutateGeneratedInputsBeforeVendorize("PackageManagedRebuild_InvalidDescriptor_WarnsAndRestoresPackageOutputs_AddedParam");
            _ctx.AvDesc.baseAnimationLayers = null;
            EditorUtility.SetDirty(_ctx.AvDesc);
            AssetDatabase.SaveAssets();
            LogAssert.Expect(LogType.Warning, new Regex(@"^\[ASM-Lite\] Package-managed rebuild aborted because avatar descriptor generated-asset references could not be safely retargeted\..*$"));

            var window = ScriptableObject.CreateInstance<ASMLiteWindow>();
            try
            {
                window.SelectAvatarForAutomation(_ctx.AvDesc);
                window.RebuildForAutomation();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
            }

            _ctx.Comp = _ctx.AvDesc.GetComponentInChildren<ASMLiteComponent>(true);
            Assert.IsNotNull(_ctx.Comp,
                "PackageManagedRebuild_InvalidDescriptor_WarnsAndRestoresPackageOutputs: invalid descriptor rebuild should keep the editable component attached.");
            Assert.IsFalse(_ctx.Comp.useVendorizedGeneratedAssets,
                "PackageManagedRebuild_InvalidDescriptor_WarnsAndRestoresPackageOutputs: invalid descriptor rebuild should not switch generated-assets mode.");
            baseline.AssertMatches("PackageManagedRebuild_InvalidDescriptor_WarnsAndRestoresPackageOutputs");
        }
    }
}
