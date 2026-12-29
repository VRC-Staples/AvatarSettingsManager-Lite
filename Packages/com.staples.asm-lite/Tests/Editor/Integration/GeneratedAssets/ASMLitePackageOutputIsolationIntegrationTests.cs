using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.TestTools;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using ASMLite.Editor;

namespace ASMLite.Tests.Editor
{
    [TestFixture]
    [Category("Headless")]
    [Category("Integration")]
    public class ASMLiteAttachedVendorizePackageOutputIsolationIntegrationTests : ASMLitePackageOutputIsolationIntegrationTestBase
    {
        [TestCase(1)]
        [TestCase(8)]
        public void Build_TwoAvatars_KeepIndependentGraphsAndPackageBytes(int slotCount)
        {
            var packageBaseline = PackageOutputBytesSnapshot.Capture();
            ASMLiteTestFixtures.AddExpressionParam(_ctx, "FirstAvatarValue", VRCExpressionParameters.ValueType.Float, 0.25f);
            _ctx.Comp.slotCount = slotCount;
            _ctx.Comp.useCustomRootName = true;
            _ctx.Comp.customRootName = "First avatar presets";
            Assert.GreaterOrEqual(ASMLiteBuilder.Build(_ctx.Comp), 0, ASMLiteBuilder.GetLatestBuildDiagnosticResult().ToLogString());
            string firstDir = ASMLiteAssetPaths.ResolveGeneratedDirectory(_ctx.Comp);
            Assert.IsTrue(ASMLiteGeneratedAssetMirrorService.IsOwnedWorkingFolder(_ctx.AvDesc, firstDir));
            AssertLiveFullControllerReferencesUnderPrefix(firstDir, "First avatar owns its generated graph.");
            var firstBytes = Directory.GetFiles(PackageOutputBytesSnapshot.ToFullPath(firstDir))
                .ToDictionary(path => path, File.ReadAllBytes);

            var second = UnityEngine.Object.Instantiate(_ctx.AvatarGo);
            second.name = "SecondFixtureAvatar";
            try
            {
                var secondDescriptor = second.GetComponent<VRCAvatarDescriptor>();
                var secondComponent = second.GetComponentInChildren<ASMLiteComponent>(true);
                secondComponent.slotCount = slotCount == 1 ? 8 : 1;
                secondComponent.customRootName = "Second avatar presets";
                Assert.GreaterOrEqual(ASMLiteBuilder.Build(secondComponent), 0, ASMLiteBuilder.GetLatestBuildDiagnosticResult().ToLogString());
                string secondDir = ASMLiteAssetPaths.ResolveGeneratedDirectory(secondComponent);
                Assert.AreNotEqual(firstDir, secondDir);
                Assert.IsTrue(ASMLiteGeneratedAssetMirrorService.IsOwnedWorkingFolder(secondDescriptor, secondDir));
                var secondParameters = AssetDatabase.LoadAssetAtPath<VRCExpressionParameters>(secondDir + "/" + Path.GetFileName(ASMLiteAssetPaths.ExprParams));
                Assert.IsTrue(secondParameters.parameters.Any(parameter => parameter.name == "ASMLite_Bak_S" + secondComponent.slotCount + "_FirstAvatarValue"));
                var secondMenu = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(secondDir + "/" + Path.GetFileName(ASMLiteAssetPaths.Menu));
                Assert.AreEqual("Second avatar presets", secondMenu.controls[0].name);
                foreach (var file in firstBytes)
                    CollectionAssert.AreEqual(file.Value, File.ReadAllBytes(file.Key), file.Key);
                AssertLiveFullControllerReferencesUnderPrefix(firstDir, "Building a second avatar must not change the first avatar's wiring.");
                packageBaseline.AssertMatches(nameof(Build_TwoAvatars_KeepIndependentGraphsAndPackageBytes));
            }
            finally
            {
                ASMLiteTestFixtures.TearDownTestAvatar(second);
            }
        }

        [Test]
        public void Build_StagingFailure_PreservesPreviousAvatarGraphAndPackageBytes()
        {
            Assert.GreaterOrEqual(ASMLiteBuilder.Build(_ctx.Comp), 0);
            string generatedDir = ASMLiteAssetPaths.ResolveGeneratedDirectory(_ctx.Comp);
            var files = Directory.GetFiles(PackageOutputBytesSnapshot.ToFullPath(generatedDir)).ToDictionary(path => path, File.ReadAllBytes);
            var packageBaseline = PackageOutputBytesSnapshot.Capture();
            ASMLiteBuildDiagnosticResult result;
            using (ASMLiteGeneratedAssetMirrorService.PushFailurePointForTesting(ASMLiteGeneratedAssetMirrorTestFailurePoint.AfterStagedCopy))
                result = ASMLiteBuilder.TryBuildWithDiagnostics(_ctx.Comp, out _);
            Assert.IsFalse(result.Success);
            foreach (var file in files)
                CollectionAssert.AreEqual(file.Value, File.ReadAllBytes(file.Key), file.Key);
            AssertLiveFullControllerReferencesUnderPrefix(generatedDir, "Failed staging must preserve prior live references.");
            packageBaseline.AssertMatches(nameof(Build_StagingFailure_PreservesPreviousAvatarGraphAndPackageBytes));
        }

        [Test]
        public void StageVendorizedMirror_RejectsExternalMenuBeforeRewritingItsLinks()
        {
            Assert.GreaterOrEqual(ASMLiteBuilder.Build(_ctx.Comp), 0);
            string directory = ASMLiteAssetPaths.ResolveGeneratedDirectory(_ctx.Comp);
            var root = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(
                ASMLiteAssetPaths.InGeneratedDirectory(directory, ASMLiteAssetPaths.Menu));
            var original = root.controls[0].subMenu;
            var external = _ctx.MenuAsset;
            external.controls.Add(new VRCExpressionsMenu.Control
            {
                type = VRCExpressionsMenu.Control.ControlType.SubMenu, subMenu = original,
            });
            EditorUtility.SetDirty(external);
            AssetDatabase.SaveAssetIfDirty(external);
            string externalPath = AssetDatabase.GetAssetPath(external);
            byte[] before = File.ReadAllBytes(externalPath);
            try
            {
                root.controls[0].subMenu = external;
                EditorUtility.SetDirty(root);
                AssetDatabase.SaveAssetIfDirty(root);
                var result = ASMLiteGeneratedAssetMirrorService.StageVendorizedMirror(_ctx.AvDesc, directory);
                Assert.IsFalse(result.Success);
                StringAssert.Contains("external submenu", result.Remediation);
                Assert.AreSame(original, external.controls.Last().subMenu);
                Assert.IsFalse(EditorUtility.IsDirty(external));
                CollectionAssert.AreEqual(before, File.ReadAllBytes(externalPath));
            }
            finally
            {
                root.controls[0].subMenu = original;
                EditorUtility.SetDirty(root);
                AssetDatabase.SaveAssetIfDirty(root);
            }
        }

        [Test]
        public void FixtureSnapshot_PreservesModifiedOutputAndPreExistingUntrackedFile()
        {
            string output = PackageOutputBytesSnapshot.ToFullPath(ASMLiteAssetPaths.FXController);
            string extra = Path.Combine(Path.GetDirectoryName(output), "UserBaseline-" + Guid.NewGuid().ToString("N") + ".txt");
            File.AppendAllText(output, "\n# pre-existing local output edit\n");
            File.WriteAllText(extra, "pre-existing untracked work");
            AssetDatabase.Refresh();
            byte[] outputBytes = File.ReadAllBytes(output);
            byte[] extraBytes = File.ReadAllBytes(extra);
            var baseline = ASMLitePackageGeneratedOutputSnapshot.Capture();

            File.AppendAllText(output, "\n# fixture mutation\n");
            File.WriteAllText(extra, "fixture mutation");
            baseline.Restore();

            CollectionAssert.AreEqual(outputBytes, File.ReadAllBytes(output));
            CollectionAssert.AreEqual(extraBytes, File.ReadAllBytes(extra));
        }

        [Test]
        public void VendorizeAndDetach_ChildFailureAndOuterRestoreFailure_ReturnsRecoveryDiagnostic()
        {
            PreparePackageManagedAvatarForVendorize("NestedRestoreFailure");
            int restoresPrepared = 0;
            ASMLiteLifecycleTransactionResult result;
            using (ASMLiteLifecycleTransactionService.PushFailurePointForTesting(ASMLiteLifecycleTransactionTestFailurePoint.AfterLiveFullControllerRetarget))
            using (ASMLitePackageGeneratedOutputSnapshot.PushRestorePhaseForTesting(phase =>
            {
                if (phase == "prepared" && ++restoresPrepared == 3)
                    throw new IOException("Injected outer restore failure.");
            }))
                result = ASMLiteLifecycleTransactionService.ExecuteVendorizeAndDetach(_ctx.Comp, _ctx.AvDesc);

            Assert.AreEqual(3, restoresPrepared, "The child restores package bytes before and after working-graph rollback; the third restore is the outer operation.");
            Assert.IsFalse(result.Success);
            Assert.AreEqual(ASMLiteLifecycleOperation.VendorizeAndDetach, result.Operation);
            Assert.IsFalse(result.RollbackSucceeded);
            Assert.AreEqual("ASMLITE_PACKAGE_OUTPUT_RESTORE_FAILED", result.Diagnostic.Code);
            Assert.IsNotNull(result.Diagnostic.InnerDiagnostic, "Preserve the failed child diagnostic.");
            Assert.IsFalse(result.Diagnostic.InnerDiagnostic.Success);
            StringAssert.Contains("Injected attached-vendorize failure after live FullController", result.Diagnostic.InnerDiagnostic.Message);
            StringAssert.Contains("Injected outer restore failure", result.Remediation);
            Assert.IsNotNull(_ctx.Comp);
        }

        [Test]
        public void DirectDeliveryVerification_MissingGeneratedSubmenu_RejectsPartialDelivery()
        {
            const string source = "VerificationSource";
            _ctx.Comp.slotCount = 2;
            ASMLiteTestFixtures.AddExpressionParam(_ctx, source, VRCExpressionParameters.ValueType.Int);
            Assert.AreEqual(1, ASMLiteBuilder.Build(_ctx.Comp));
            string workingDir = ASMLiteAssetPaths.ResolveGeneratedDirectory(_ctx.Comp);
            Assert.AreEqual(ASMLiteGeneratedAssetMirrorService.ResolveAvatarWorkingDirectory(_ctx.AvDesc), workingDir);

            Assert.IsTrue(ASMLiteBuilder.TryDetachToDirectDelivery(_ctx.Comp, out string detail), detail);
            CollectionAssert.AreEquivalent(
                new[] { source, ASMLiteBuilder.CtrlParam, $"ASMLite_Bak_S1_{source}", $"ASMLite_Bak_S2_{source}" },
                _ctx.AvDesc.expressionParameters.parameters.Select(parameter => parameter.name));
            var rootControl = _ctx.AvDesc.expressionsMenu.controls.Single();
            Assert.AreEqual(workingDir + "/" + ASMLiteGeneratedOwnershipPolicy.PresetsMenuFileName,
                AssetDatabase.GetAssetPath(rootControl.subMenu));
            Assert.IsTrue(ASMLiteLifecycleVerification.VerifyDirectDeliveryState(
                _ctx.Comp, _ctx.AvDesc, ASMLiteInstallationState.Detached, string.Empty,
                out string failureMessage, out string failureContext), failureMessage);

            rootControl.subMenu = null;

            Assert.IsFalse(ASMLiteLifecycleVerification.VerifyDirectDeliveryState(
                _ctx.Comp, _ctx.AvDesc, ASMLiteInstallationState.Detached, string.Empty,
                out failureMessage, out failureContext));
            StringAssert.Contains("menu: False, parameters: True, FX: True", failureMessage);
            Assert.AreEqual(_ctx.AvatarGo.name, failureContext);
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void Detach_IncompleteMenu_FailsBeforeMutation(bool vendorize, bool missingMenu)
        {
            _ctx.Comp.useCustomRootName = true;
            _ctx.Comp.customRootName = "Inventory";
            if (missingMenu)
                _ctx.AvDesc.expressionsMenu = null;
            else
                for (int i = 0; i < 8; i++)
                    _ctx.MenuAsset.controls.Add(new VRCExpressionsMenu.Control
                    {
                        name = i == 0 ? "Inventory" : i == 1 ? ASMLiteBuilder.DefaultRootControlName : "User " + i,
                        type = VRCExpressionsMenu.Control.ControlType.SubMenu,
                        subMenu = _ctx.MenuAsset,
                    });
            EditorUtility.SetDirty(_ctx.MenuAsset);
            AssetDatabase.SaveAssets();
            var packageBaseline = PackageOutputBytesSnapshot.Capture();
            string menuBefore = EditorJsonUtility.ToJson(_ctx.MenuAsset);
            string parametersBefore = EditorJsonUtility.ToJson(_ctx.ParamsAsset);
            string controllerBefore = EditorJsonUtility.ToJson(_ctx.Ctrl);

            var result = vendorize
                ? ASMLiteLifecycleTransactionService.ExecuteVendorizeAndDetach(_ctx.Comp, _ctx.AvDesc)
                : ASMLiteLifecycleTransactionService.ExecuteDetachToDirectDelivery(_ctx.Comp, _ctx.AvDesc);

            Assert.IsFalse(result.Success);
            Assert.AreEqual(ASMLiteLifecycleTransactionStage.Preflight, result.FailedStage);
            Assert.IsFalse(result.RollbackAttempted, "Reject the operation before touching any assets.");
            Assert.IsNotNull(_ctx.Comp);
            Assert.IsFalse(_ctx.Comp.useVendorizedGeneratedAssets);
            Assert.AreEqual(menuBefore, EditorJsonUtility.ToJson(_ctx.MenuAsset));
            Assert.AreEqual(parametersBefore, EditorJsonUtility.ToJson(_ctx.ParamsAsset));
            Assert.AreEqual(controllerBefore, EditorJsonUtility.ToJson(_ctx.Ctrl));
            packageBaseline.AssertMatches(nameof(Detach_IncompleteMenu_FailsBeforeMutation));
        }

        [Test]
        public void AttachedVendorize_RestoresPackageGeneratedOutputs_AfterRetarget()
        {
            PreparePackageManagedAvatarForVendorize("AttachedVendorize_RestoresPackageGeneratedOutputs_AfterRetarget");
            string workingDir = ASMLiteAssetPaths.ResolveGeneratedDirectory(_ctx.Comp);
            string oldWorkingGuid = AssetDatabase.AssetPathToGUID(workingDir + "/" + Path.GetFileName(ASMLiteAssetPaths.Menu));
            var priorMirror = ASMLiteGeneratedAssetMirrorService.StageVendorizedMirror(_ctx.AvDesc, workingDir);
            Assert.IsTrue(priorMirror.Success, priorMirror.ToLogString());
            Assert.IsTrue(ASMLiteGeneratedAssetMirrorService.FinalizeVendorizedMirror(priorMirror).Success);
            string oldMirrorGuid = AssetDatabase.AssetPathToGUID(priorMirror.TargetPath + "/" + Path.GetFileName(ASMLiteAssetPaths.Menu));
            var baseline = PackageOutputBytesSnapshot.Capture();
            MutateGeneratedInputsBeforeVendorize("AttachedVendorize_RestoresPackageGeneratedOutputs_AfterRetarget_AddedParam");

            int restoresPrepared = 0;
            int replacementsDeleted = 0;
            bool backupsObserved = false;
            ASMLiteLifecycleTransactionResult result;
            using (ASMLitePackageGeneratedOutputSnapshot.PushRestorePhaseForTesting(phase =>
            {
                if (phase == "prepared")
                {
                    if (++restoresPrepared != 1
                        || !AssetDatabase.GUIDToAssetPath(oldMirrorGuid).Contains("GeneratedAssets__backup__")
                        || !AssetDatabase.GUIDToAssetPath(oldWorkingGuid).Contains("GeneratedAssets__backup__"))
                        throw new IOException("Package restoration attempted twice or after graph backup retirement.");
                    backupsObserved = true;
                }
                if (phase == "replacement-deleted")
                    replacementsDeleted++;
            }))
                result = ASMLiteLifecycleTransactionService.ExecuteAttachedVendorize(_ctx.Comp, _ctx.AvDesc);

            Assert.IsTrue(result.Success,
                "AttachedVendorize_RestoresPackageGeneratedOutputs_AfterRetarget: vendorize should succeed for a valid package-managed avatar.");
            Assert.AreEqual(1, restoresPrepared, "Successful attached vendorize must have one package restoration owner.");
            Assert.AreEqual(1, replacementsDeleted, "The real snapshot must replace package roots only once on success.");
            Assert.IsTrue(backupsObserved, "Keep both original graph identities recoverable through restoration.");
            Assert.IsTrue(_ctx.Comp.useVendorizedGeneratedAssets);
            Assert.AreEqual(priorMirror.TargetPath, _ctx.Comp.vendorizedGeneratedAssetsPath);
            Assert.AreEqual(ASMLiteInstallationState.Vendorized, result.AfterState);
            Assert.IsFalse(result.RollbackAttempted);
            Assert.GreaterOrEqual(result.DiscoveredParamCount, 0);
            // Default GUID lookups include recently deleted assets; require a live GUID round trip.
            Assert.AreNotEqual(oldMirrorGuid, AssetDatabase.AssetPathToGUID(AssetDatabase.GUIDToAssetPath(oldMirrorGuid), AssetPathToGUIDOptions.OnlyExistingAssets), "Retire the prior mirror only after commit.");
            Assert.AreNotEqual(oldWorkingGuid, AssetDatabase.AssetPathToGUID(AssetDatabase.GUIDToAssetPath(oldWorkingGuid), AssetPathToGUIDOptions.OnlyExistingAssets), "Retire the prior working graph only after commit.");
            Assert.IsNotNull(result.MirrorResult,
                "AttachedVendorize_RestoresPackageGeneratedOutputs_AfterRetarget: vendorize should report the avatar-local generated-assets mirror.");
            Assert.IsTrue(AssetDatabase.IsValidFolder(result.MirrorResult.TargetPath),
                "AttachedVendorize_RestoresPackageGeneratedOutputs_AfterRetarget: vendorized mirror folder should exist after successful vendorize.");
            AssertDescriptorGeneratedAssetReferencesUnderPrefix(result.MirrorResult.TargetPath,
                "AttachedVendorize_RestoresPackageGeneratedOutputs_AfterRetarget: descriptor references should remain on avatar-local generated assets after package outputs are restored.");
            AssertLiveFullControllerReferencesUnderPrefix(result.MirrorResult.TargetPath,
                "AttachedVendorize_RestoresPackageGeneratedOutputs_AfterRetarget: live FullController references should remain on avatar-local generated assets after package outputs are restored.");
            var ownership = ASMLiteGeneratedAssetMirrorService.ValidateVendorizedFolderForDelete(_ctx.AvDesc, result.MirrorResult.TargetPath);
            Assert.IsTrue(ownership.Success, ownership.Message);
            baseline.AssertMatches("AttachedVendorize_RestoresPackageGeneratedOutputs_AfterRetarget");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AttachedVendorize_PackageRestoreFailureBeforeCommit_RecoversOrIdentifiesBothBackups(bool refuseRollback)
        {
            const string aid = "AttachedVendorize_PreCommitRestoreFailure";
            PreparePackageManagedAvatarForVendorize(aid);
            string workingDir = ASMLiteAssetPaths.ResolveGeneratedDirectory(_ctx.Comp);
            var priorMirror = ASMLiteGeneratedAssetMirrorService.StageVendorizedMirror(_ctx.AvDesc, workingDir);
            Assert.IsTrue(priorMirror.Success, priorMirror.ToLogString());
            Assert.IsTrue(ASMLiteGeneratedAssetMirrorService.FinalizeVendorizedMirror(priorMirror).Success);
            string mirrorDir = priorMirror.TargetPath;
            var graphFiles = new[] { workingDir, mirrorDir }
                .SelectMany(dir => Directory.GetFiles(Path.GetFullPath(dir), "*", SearchOption.AllDirectories)
                    .Append(Path.GetFullPath(dir + ".meta")))
                .ToDictionary(path => path, File.ReadAllBytes);
            var graphGuids = new[] { workingDir, mirrorDir }
                .SelectMany(dir => AssetDatabase.FindAssets(string.Empty, new[] { dir }))
                .ToDictionary(AssetDatabase.GUIDToAssetPath, guid => guid);
            string oldMirrorGuid = AssetDatabase.AssetPathToGUID(mirrorDir + "/" + Path.GetFileName(ASMLiteAssetPaths.Menu));
            string oldWorkingGuid = AssetDatabase.AssetPathToGUID(workingDir + "/" + Path.GetFileName(ASMLiteAssetPaths.Menu));
            string previousPath = _ctx.Comp.vendorizedGeneratedAssetsPath;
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
            var liveBefore = readLiveReferences();
            var baseline = PackageOutputBytesSnapshot.Capture();
            MutateGeneratedInputsBeforeVendorize(aid + "_AddedParam");
            bool injected = false;
            bool selectedGraphObserved = false;
            string mirrorBackup = null;
            string workingBackup = null;
            IDisposable rollbackFailure = null;
            ASMLiteLifecycleTransactionResult result;
            try
            {
                using (ASMLitePackageGeneratedOutputSnapshot.PushRestorePhaseForTesting(phase =>
                {
                    if (phase != "replacement-deleted" || injected)
                        return;
                    injected = true;
                    selectedGraphObserved = _ctx.Comp.useVendorizedGeneratedAssets
                        && _ctx.Comp.vendorizedGeneratedAssetsPath == mirrorDir
                        && AssetDatabase.GetAssetPath(_ctx.AvDesc.expressionsMenu) == mirrorDir + "/" + Path.GetFileName(ASMLiteAssetPaths.Menu)
                        && readLiveReferences().All(reference => AssetDatabase.GetAssetPath(reference).StartsWith(mirrorDir + "/", StringComparison.Ordinal));
                    mirrorBackup = Path.GetDirectoryName(AssetDatabase.GUIDToAssetPath(oldMirrorGuid)).Replace('\\', '/');
                    workingBackup = Path.GetDirectoryName(AssetDatabase.GUIDToAssetPath(oldWorkingGuid)).Replace('\\', '/');
                    if (refuseRollback)
                        rollbackFailure = ASMLiteGeneratedAssetMirrorService.PushFailurePointForTesting(ASMLiteGeneratedAssetMirrorTestFailurePoint.DuringMirrorRollback);
                    throw new IOException("Injected attached-vendorize pre-commit package restore failure.");
                }))
                    result = ASMLiteLifecycleTransactionService.ExecuteAttachedVendorize(_ctx.Comp, _ctx.AvDesc);
            }
            finally
            {
                rollbackFailure?.Dispose();
            }

            Assert.IsTrue(injected);
            Assert.IsTrue(selectedGraphObserved, "Restoration must run after selecting the replacement descriptor/live/component graph.");
            StringAssert.Contains("GeneratedAssets__backup__", mirrorBackup);
            StringAssert.Contains("GeneratedAssets__backup__", workingBackup);
            Assert.IsFalse(result.Success);
            Assert.IsTrue(result.RollbackAttempted);
            Assert.AreEqual(!refuseRollback, result.RollbackSucceeded, result.ToLogString());
            Assert.GreaterOrEqual(result.DiscoveredParamCount, 0);
            Assert.AreEqual("ASMLITE_PACKAGE_OUTPUT_RESTORE_FAILED", result.Diagnostic.Code, "Preserve the typed package failure even if graph rollback also fails.");
            Assert.IsFalse(_ctx.Comp.useVendorizedGeneratedAssets);
            Assert.AreEqual(previousPath, _ctx.Comp.vendorizedGeneratedAssetsPath);
            foreach (var asset in graphGuids)
            {
                string actualPath = AssetDatabase.GUIDToAssetPath(asset.Value);
                string originalDir = ASMLiteGeneratedOwnershipPolicy.PathStartsWith(asset.Key, workingDir) ? workingDir : mirrorDir;
                string expectedDir = refuseRollback ? (originalDir == workingDir ? workingBackup : mirrorBackup) : originalDir;
                Assert.AreEqual(expectedDir + asset.Key.Substring(originalDir.Length), actualPath, "Preserve each old graph asset identity.");
            }
            foreach (var file in graphFiles)
            {
                string originalDir = file.Key.StartsWith(Path.GetFullPath(workingDir), StringComparison.Ordinal) ? workingDir : mirrorDir;
                string expectedDir = refuseRollback ? (originalDir == workingDir ? workingBackup : mirrorBackup) : originalDir;
                string restoredPath = Path.GetFullPath(expectedDir) + file.Key.Substring(Path.GetFullPath(originalDir).Length);
                CollectionAssert.AreEqual(file.Value, File.ReadAllBytes(restoredPath), "Preserve original graph bytes and metadata: " + file.Key);
            }
            if (refuseRollback)
            {
                Assert.IsNotNull(result.Diagnostic.InnerDiagnostic, "Keep the rollback failure nested under the original package diagnostic.");
                StringAssert.Contains(mirrorBackup, result.ToLogString());
                StringAssert.Contains(workingBackup, result.ToLogString());
                Assert.IsTrue(AssetDatabase.IsValidFolder(mirrorBackup));
                Assert.IsTrue(AssetDatabase.IsValidFolder(workingBackup));
            }
            else
            {
                Assert.AreEqual(oldMenu, _ctx.AvDesc.expressionsMenu);
                Assert.AreEqual(oldParameters, _ctx.AvDesc.expressionParameters);
                Assert.AreEqual(oldFx, _ctx.AvDesc.baseAnimationLayers[FindFxLayerIndex(_ctx.AvDesc)].animatorController);
                CollectionAssert.AreEqual(liveBefore, readLiveReferences(), "Restore actual independent FullController identities.");
            }
            var recovery = Regex.Match(result.Diagnostic.Remediation, @"Verified recovery copies retained at '([^']+)'");
            Assert.IsTrue(recovery.Success, result.ToLogString());
            string recoveryDir = recovery.Groups[1].Value;
            Assert.IsTrue(File.Exists(Path.Combine(recoveryDir, "RECOVERY.txt")));
            Assert.IsTrue(File.Exists(Path.Combine(recoveryDir, "captured-baseline", "roots.txt")));
            Assert.IsTrue(File.Exists(Path.Combine(recoveryDir, "pre-restore", "roots.txt")));
            baseline.AssertMatches(aid);
        }

        [Test]
        public void AttachedVendorize_CleanupFailureAfterCommit_RetainsMirrorWithoutRollbackOrSecondRestore()
        {
            const string aid = "AttachedVendorize_CommittedCleanupFailure";
            PreparePackageManagedAvatarForVendorize(aid);
            string workingDir = ASMLiteAssetPaths.ResolveGeneratedDirectory(_ctx.Comp);
            var priorMirror = ASMLiteGeneratedAssetMirrorService.StageVendorizedMirror(_ctx.AvDesc, workingDir);
            Assert.IsTrue(priorMirror.Success, priorMirror.ToLogString());
            Assert.IsTrue(ASMLiteGeneratedAssetMirrorService.FinalizeVendorizedMirror(priorMirror).Success);
            string mirrorDir = priorMirror.TargetPath;
            string menuPath = mirrorDir + "/" + Path.GetFileName(ASMLiteAssetPaths.Menu);
            string oldMirrorGuid = AssetDatabase.AssetPathToGUID(menuPath);
            byte[] oldMirrorBytes = File.ReadAllBytes(Path.GetFullPath(menuPath));
            string oldWorkingGuid = AssetDatabase.AssetPathToGUID(workingDir + "/" + Path.GetFileName(ASMLiteAssetPaths.Menu));
            var baseline = PackageOutputBytesSnapshot.Capture();
            MutateGeneratedInputsBeforeVendorize(aid + "_AddedParam");
            var logs = new List<string>();
            Application.LogCallback record = (message, stack, type) => logs.Add(message);
            IDisposable cleanupFailure = null;
            int restoresPrepared = 0;
            int replacementsDeleted = 0;
            LogAssert.Expect(LogType.Warning, new Regex(@"Attached vendorize committed; recovery backup cleanup incomplete at 'Assets/ASM-Lite/[^']+/GeneratedAssets__backup__[a-f0-9]{8}'\..*Injected failure before mirror finalization"));
            ASMLiteLifecycleTransactionResult result;
            Application.logMessageReceived += record;
            try
            {
                using (ASMLitePackageGeneratedOutputSnapshot.PushRestorePhaseForTesting(phase =>
                {
                    if (phase == "prepared")
                    {
                        if (++restoresPrepared != 1)
                            throw new IOException("Package restoration attempted again after commit/cleanup.");
                        cleanupFailure = ASMLiteGeneratedAssetMirrorService.PushFailurePointForTesting(ASMLiteGeneratedAssetMirrorTestFailurePoint.BeforeFinalize);
                    }
                    if (phase == "replacement-deleted")
                        replacementsDeleted++;
                }))
                    result = ASMLiteLifecycleTransactionService.ExecuteAttachedVendorize(_ctx.Comp, _ctx.AvDesc);
            }
            finally
            {
                cleanupFailure?.Dispose();
                Application.logMessageReceived -= record;
            }

            Assert.IsTrue(result.Success, result.ToLogString());
            Assert.IsFalse(result.RollbackAttempted, "Cleanup refusal must not claim rollback of a verified commit.");
            Assert.AreEqual(1, restoresPrepared);
            Assert.AreEqual(1, replacementsDeleted);
            Assert.GreaterOrEqual(result.DiscoveredParamCount, 0);
            Assert.AreEqual(ASMLiteInstallationState.Vendorized, result.AfterState);
            Assert.IsTrue(_ctx.Comp.useVendorizedGeneratedAssets);
            Assert.AreEqual(mirrorDir, _ctx.Comp.vendorizedGeneratedAssetsPath);
            Assert.AreNotEqual(oldMirrorGuid, AssetDatabase.AssetPathToGUID(menuPath));
            AssertDescriptorGeneratedAssetReferencesUnderPrefix(mirrorDir, aid);
            AssertLiveFullControllerReferencesUnderPrefix(mirrorDir, aid);
            string retainedMenu = AssetDatabase.GUIDToAssetPath(oldMirrorGuid);
            StringAssert.Contains("GeneratedAssets__backup__", retainedMenu);
            CollectionAssert.AreEqual(oldMirrorBytes, File.ReadAllBytes(Path.GetFullPath(retainedMenu)));
            string recoveryDir = Path.GetDirectoryName(retainedMenu).Replace('\\', '/');
            Assert.IsTrue(logs.Any(message => message.Contains(recoveryDir) && message.Contains("Recovery backup retained.")), "Name the actual retained delivery backup.");
            Assert.AreNotEqual(oldWorkingGuid, AssetDatabase.AssetPathToGUID(AssetDatabase.GUIDToAssetPath(oldWorkingGuid), AssetPathToGUIDOptions.OnlyExistingAssets), "Attempt independent working backup cleanup despite mirror cleanup refusal.");
            baseline.AssertMatches(aid);
        }

        [Test]
        public void AttachedVendorize_RestoreFailure_ReturnsFailure()
        {
            PreparePackageManagedAvatarForVendorize("AttachedVendorize_RestoreFailure_ReturnsFailure");
            MutateGeneratedInputsBeforeVendorize("AttachedVendorize_RestoreFailure_ReturnsFailure_AddedParam");

            ASMLiteLifecycleTransactionResult result;
            using (ASMLitePackageGeneratedOutputSnapshot.PushRestoreFailureForTesting("Injected package-output restore failure for attached vendorize isolation coverage."))
                result = ASMLiteLifecycleTransactionService.ExecuteAttachedVendorize(_ctx.Comp, _ctx.AvDesc);

            Assert.IsFalse(result.Success,
                "AttachedVendorize_RestoreFailure_ReturnsFailure: vendorize should fail closed when package-output restore fails.");
            Assert.AreEqual(ASMLiteLifecycleTransactionStage.Execute, result.FailedStage,
                "AttachedVendorize_RestoreFailure_ReturnsFailure: restore failure should surface as an execute-stage lifecycle failure.");
            StringAssert.Contains("package generated output", result.Message.ToLowerInvariant(),
                "AttachedVendorize_RestoreFailure_ReturnsFailure: failure message should identify package generated outputs.");
            StringAssert.Contains(ASMLiteAssetPaths.GeneratedDir, result.ContextPath,
                "AttachedVendorize_RestoreFailure_ReturnsFailure: failure context should name the generated-assets package path.");
            StringAssert.Contains(ASMLiteAssetPaths.Prefab, result.ContextPath,
                "AttachedVendorize_RestoreFailure_ReturnsFailure: failure context should name the package prefab path.");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AttachedVendorize_FinalizeException_RestoresPackageOutputsAndPriorMirror(bool priorMirror)
        {
            const string aid = "Vendorize_FinalizeException";
            PreparePackageManagedAvatarForVendorize(aid);
            var baseline = PackageOutputBytesSnapshot.Capture();
            var oldMenu = _ctx.AvDesc.expressionsMenu;
            var oldParameters = _ctx.AvDesc.expressionParameters;
            var oldFx = _ctx.AvDesc.baseAnimationLayers[FindFxLayerIndex(_ctx.AvDesc)].animatorController;
            var existing = ASMLiteGeneratedAssetMirrorService.StageVendorizedMirror(
                _ctx.AvDesc, ASMLiteAssetPaths.ResolveGeneratedDirectory(_ctx.Comp));
            Assert.IsTrue(existing.Success, existing.Message);
            Assert.IsTrue(ASMLiteGeneratedAssetMirrorService.FinalizeVendorizedMirror(existing).Success);
            Assert.IsTrue(ASMLiteGeneratedAssetMirrorService.ValidateVendorizedFolderForDelete(_ctx.AvDesc, existing.TargetPath).Success);
            string mirrorMenu = existing.TargetPath + "/" + Path.GetFileName(ASMLiteAssetPaths.Menu);
            string guid = AssetDatabase.AssetPathToGUID(mirrorMenu);
            byte[] bytes = File.ReadAllBytes(Path.GetFullPath(mirrorMenu));
            if (!priorMirror)
                Assert.IsTrue(AssetDatabase.DeleteAsset(existing.TargetPath));
            MutateGeneratedInputsBeforeVendorize(aid + "_AddedParam");

            ASMLiteLifecycleTransactionResult result;
            using (ASMLiteGeneratedAssetMirrorService.PushFailurePointForTesting(ASMLiteGeneratedAssetMirrorTestFailurePoint.BeforeFinalize))
                result = ASMLiteWindowOperations.ExecuteAttachedVendorize(_ctx.Comp, _ctx.AvDesc);

            Assert.IsFalse(result.Success);
            Assert.IsTrue(result.RollbackAttempted, result.ToLogString());
            Assert.IsTrue(result.RollbackSucceeded, result.ToLogString());
            Assert.IsFalse(_ctx.Comp.useVendorizedGeneratedAssets);
            Assert.AreEqual(oldMenu, _ctx.AvDesc.expressionsMenu);
            Assert.AreEqual(oldParameters, _ctx.AvDesc.expressionParameters);
            Assert.AreEqual(oldFx, _ctx.AvDesc.baseAnimationLayers[FindFxLayerIndex(_ctx.AvDesc)].animatorController);
            AssertLiveFullControllerReferencesUnderPrefix(ASMLiteAssetPaths.ResolveGeneratedDirectory(_ctx.Comp), aid);
            Assert.AreEqual(priorMirror, AssetDatabase.IsValidFolder(existing.TargetPath));
            if (priorMirror)
            {
                Assert.AreEqual(guid, AssetDatabase.AssetPathToGUID(mirrorMenu));
                CollectionAssert.AreEqual(bytes, File.ReadAllBytes(Path.GetFullPath(mirrorMenu)));
            }
            baseline.AssertMatches(aid);
        }

        [Test]
        public void DirectDelivery_RollbackSnapshot_RestoresNestedMenuContent()
        {
            PreparePackageManagedAvatarForVendorize(nameof(DirectDelivery_RollbackSnapshot_RestoresNestedMenuContent));
            var vendorize = ASMLiteWindowOperations.ExecuteAttachedVendorize(_ctx.Comp, _ctx.AvDesc);
            Assert.IsTrue(vendorize.Success, vendorize.ToLogString());
            var nestedMenu = _ctx.AvDesc.expressionsMenu.controls[0].subMenu;
            Assert.IsNotNull(nestedMenu);
            Assert.Greater(nestedMenu.controls.Count, 0);
            string before = EditorJsonUtility.ToJson(nestedMenu);
            string path = AssetDatabase.GetAssetPath(nestedMenu);
            string guid = AssetDatabase.AssetPathToGUID(path);
            using (var snapshot = ASMLiteDirectDeliveryRollbackSnapshot.Capture(_ctx.AvDesc))
            {
                nestedMenu.controls.Clear();
                EditorUtility.SetDirty(nestedMenu);
                AssetDatabase.SaveAssetIfDirty(nestedMenu);
                Assert.IsTrue(snapshot.TryRestore(_ctx.AvDesc, out string context, out string remediation), context + ": " + remediation);
            }
            Assert.AreSame(nestedMenu, _ctx.AvDesc.expressionsMenu.controls[0].subMenu);
            Assert.AreEqual(guid, AssetDatabase.AssetPathToGUID(path));
            Assert.AreEqual(before, EditorJsonUtility.ToJson(nestedMenu), "Restoring only the root menu leaves mutated submenu payloads behind.");
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void DirectDelivery_Exception_RestoresAttachedAssetsAndPackageOutputs(bool vendorizeAndDetach, bool alreadyVendorized)
        {
            const string aid = "DirectDelivery_Exception";
            PreparePackageManagedAvatarForVendorize(aid);
            if (alreadyVendorized)
                Assert.IsTrue(ASMLiteWindowOperations.ExecuteAttachedVendorize(_ctx.Comp, _ctx.AvDesc).Success);
            var baseline = PackageOutputBytesSnapshot.Capture();
            string previousPath = _ctx.Comp.vendorizedGeneratedAssetsPath;
            string expectedDir = alreadyVendorized ? previousPath : ASMLiteAssetPaths.ResolveGeneratedDirectory(_ctx.Comp);
            var priorGraphs = new Dictionary<string, byte[]>();
            if (vendorizeAndDetach && !alreadyVendorized)
            {
                var prior = ASMLiteGeneratedAssetMirrorService.StageVendorizedMirror(_ctx.AvDesc, expectedDir);
                Assert.IsTrue(prior.Success, prior.ToLogString());
                Assert.IsTrue(ASMLiteGeneratedAssetMirrorService.FinalizeVendorizedMirror(prior).Success);
                foreach (string directory in new[] { expectedDir, prior.TargetPath })
                {
                    priorGraphs.Add(directory + ".meta", File.ReadAllBytes(directory + ".meta"));
                    foreach (var path in Directory.GetFiles(directory, "*", SearchOption.AllDirectories))
                        priorGraphs.Add(path, File.ReadAllBytes(path));
                }
            }
            var oldMenu = _ctx.AvDesc.expressionsMenu;
            var oldParameters = _ctx.AvDesc.expressionParameters;
            var oldFx = _ctx.AvDesc.baseAnimationLayers[FindFxLayerIndex(_ctx.AvDesc)].animatorController;
            string parametersBefore = EditorJsonUtility.ToJson(oldParameters);
            string menuDirectory = Path.GetDirectoryName(AssetDatabase.GetAssetPath(oldMenu)).Replace('\\', '/');
            var menuRoots = new[] { menuDirectory, expectedDir }.Distinct().ToArray();
            var menusBefore = AssetDatabase.FindAssets("t:VRCExpressionsMenu", menuRoots)
                .Distinct()
                .Select(AssetDatabase.GUIDToAssetPath)
                .ToDictionary(path => path, path => new
                {
                    Guid = AssetDatabase.AssetPathToGUID(path),
                    Json = EditorJsonUtility.ToJson(AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(path)),
                });
            var controllerBefore = (AnimatorController)oldFx;
            var fxBefore = controllerBefore.parameters.Select(p => (p.name, p.type, p.defaultBool, p.defaultFloat, p.defaultInt)).ToArray();
            var layerNamesBefore = controllerBefore.layers.Select(layer => layer.name).ToArray();
            var controllerHideFlags = controllerBefore.hideFlags;
            _ctx.Comp.useCustomRootName = true;
            _ctx.Comp.customRootName = "Unbuilt change before failed detach";
            if (_ctx.Comp.slotCount < 8)
                _ctx.Comp.slotCount++;

            ASMLiteLifecycleTransactionResult result;
            using (ASMLiteLifecycleTransactionService.PushFailurePointForTesting(ASMLiteLifecycleTransactionTestFailurePoint.ThrowAfterDetachExecute))
                result = vendorizeAndDetach
                    ? ASMLiteWindowOperations.ExecuteVendorizeAndDetach(_ctx.Comp, _ctx.AvDesc)
                    : ASMLiteWindowOperations.ExecuteDetachToDirectDelivery(_ctx.Comp, _ctx.AvDesc);

            Assert.IsFalse(result.Success);
            Assert.IsTrue(result.RollbackAttempted);
            Assert.IsTrue(result.RollbackSucceeded, result.ToLogString());
            Assert.AreEqual(alreadyVendorized, _ctx.Comp.useVendorizedGeneratedAssets);
            Assert.AreEqual(previousPath, _ctx.Comp.vendorizedGeneratedAssetsPath);
            Assert.AreEqual(oldMenu, _ctx.AvDesc.expressionsMenu);
            Assert.AreEqual(oldParameters, _ctx.AvDesc.expressionParameters);
            Assert.AreEqual(oldFx, _ctx.AvDesc.baseAnimationLayers[FindFxLayerIndex(_ctx.AvDesc)].animatorController);
            Assert.AreEqual(parametersBefore, EditorJsonUtility.ToJson(oldParameters));
            CollectionAssert.AreEquivalent(menusBefore.Keys,
                AssetDatabase.FindAssets("t:VRCExpressionsMenu", menuRoots).Distinct().Select(AssetDatabase.GUIDToAssetPath).ToArray(),
                "Failed detach must remove only newly created slots, including those never reachable from the descriptor.");
            foreach (var menu in menusBefore)
            {
                Assert.AreEqual(menu.Value.Guid, AssetDatabase.AssetPathToGUID(menu.Key), "Rollback must preserve submenu identity: " + menu.Key);
                Assert.AreEqual(menu.Value.Json, EditorJsonUtility.ToJson(AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(menu.Key)),
                    "Rollback must restore the complete generated menu payload: " + menu.Key);
            }
            CollectionAssert.AreEqual(fxBefore, controllerBefore.parameters.Select(p => (p.name, p.type, p.defaultBool, p.defaultFloat, p.defaultInt)).ToArray());
            CollectionAssert.AreEqual(layerNamesBefore, controllerBefore.layers.Select(layer => layer.name).ToArray());
            Assert.AreEqual(controllerHideFlags, controllerBefore.hideFlags);
            foreach (var file in priorGraphs)
                CollectionAssert.AreEqual(file.Value, File.ReadAllBytes(file.Key), "Rollback replaced or changed " + file.Key);
            AssertLiveFullControllerReferencesUnderPrefix(expectedDir, aid);
            baseline.AssertMatches(aid);
        }

        [TestCase("root")]
        [TestCase("unrelated")]
        [TestCase("sibling")]
        [TestCase("mixed")]
        [TestCase("nonowned")]
        [TestCase("menu")]
        public void AttachedReturn_RejectsUnownedDeletionWithoutChangingFilesOrReferences(string targetKind)
        {
            PreparePackageManagedAvatarForVendorize("Return_Unowned");
            Assert.IsTrue(ASMLiteWindowOperations.ExecuteAttachedVendorize(_ctx.Comp, _ctx.AvDesc).Success);
            string target = _ctx.Comp.vendorizedGeneratedAssetsPath;
            var sibling = new GameObject("OtherAvatar");
            string siblingFolder = null;
            try
            {
                if (targetKind == "root")
                    target = ASMLiteGeneratedOwnershipPolicy.VendorizedGeneratedAssetsRoot;
                else if (targetKind == "unrelated")
                    target = Path.GetDirectoryName(AssetDatabase.GetAssetPath(_ctx.ParamsAsset)).Replace('\\', '/');
                else if (targetKind == "sibling")
                {
                    var mirror = ASMLiteGeneratedAssetMirrorService.StageVendorizedMirror(sibling.AddComponent<VRCAvatarDescriptor>());
                    Assert.IsTrue(mirror.Success, mirror.Message);
                    siblingFolder = Path.GetDirectoryName(mirror.TargetPath).Replace('\\', '/');
                    Assert.IsTrue(ASMLiteGeneratedAssetMirrorService.FinalizeVendorizedMirror(mirror).Success);
                    target = mirror.TargetPath;
                }
                else if (targetKind == "mixed")
                    AssetDatabase.CreateAsset(ScriptableObject.CreateInstance<VRCExpressionsMenu>(), target + "/UserMenu.asset");
                else if (targetKind == "menu")
                {
                    _ctx.AvDesc.expressionsMenu.controls.Add(new VRCExpressionsMenu.Control
                    {
                        type = VRCExpressionsMenu.Control.ControlType.Button,
                        parameter = new VRCExpressionsMenu.Control.Parameter { name = "User" },
                    });
                    EditorUtility.SetDirty(_ctx.AvDesc.expressionsMenu);
                }
                else
                {
                    var parameters = AssetDatabase.LoadAssetAtPath<VRCExpressionParameters>(target + "/" + Path.GetFileName(ASMLiteAssetPaths.ExprParams));
                    parameters.parameters = new[] { new VRCExpressionParameters.Parameter { name = "User" } };
                    EditorUtility.SetDirty(parameters);
                }
                AssetDatabase.SaveAssets();
                _ctx.Comp.vendorizedGeneratedAssetsPath = target;
                var oldMenu = _ctx.AvDesc.expressionsMenu;
                var oldParameters = _ctx.AvDesc.expressionParameters;
                var oldFx = _ctx.AvDesc.baseAnimationLayers[FindFxLayerIndex(_ctx.AvDesc)].animatorController;
                var files = Directory.GetFiles(Path.GetFullPath(target), "*", SearchOption.AllDirectories)
                    .ToDictionary(path => path, File.ReadAllBytes);
                string assetPath = AssetDatabase.GetAssetPath(oldMenu);
                string guid = AssetDatabase.AssetPathToGUID(assetPath);

                var rejected = ASMLiteGeneratedAssetMirrorService.BackupVendorizedFolderForDelete(_ctx.AvDesc, target);
                Assert.IsFalse(rejected.Success);
                Assert.IsFalse(ASMLiteGeneratedAssetMirrorService.FinalizeVendorizedFolderDelete(_ctx.AvDesc, rejected).Success);
                var result = ASMLiteWindowOperations.ExecuteAttachedReturnToPackageManaged(_ctx.Comp, _ctx.AvDesc);

                Assert.IsFalse(result.Success);
                Assert.IsFalse(result.RollbackAttempted, "Ownership rejection must precede all mutations.");
                Assert.AreEqual(target, _ctx.Comp.vendorizedGeneratedAssetsPath);
                Assert.IsTrue(_ctx.Comp.useVendorizedGeneratedAssets);
                Assert.AreEqual(oldMenu, _ctx.AvDesc.expressionsMenu);
                Assert.AreEqual(oldParameters, _ctx.AvDesc.expressionParameters);
                Assert.AreEqual(oldFx, _ctx.AvDesc.baseAnimationLayers[FindFxLayerIndex(_ctx.AvDesc)].animatorController);
                Assert.AreEqual(guid, AssetDatabase.AssetPathToGUID(assetPath));
                CollectionAssert.AreEquivalent(files.Keys, Directory.GetFiles(Path.GetFullPath(target), "*", SearchOption.AllDirectories));
                foreach (var file in files)
                    CollectionAssert.AreEqual(file.Value, File.ReadAllBytes(file.Key));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(sibling);
                if (!string.IsNullOrEmpty(siblingFolder) && AssetDatabase.IsValidFolder(siblingFolder))
                    Assert.IsTrue(AssetDatabase.DeleteAsset(siblingFolder), "Remove only the sibling mirror created by this test.");
            }
        }

        [Test]
        public void AttachedVendorize_Rollback_RestoresPackageOutputs()
        {
            PreparePackageManagedAvatarForVendorize("AttachedVendorize_Rollback_RestoresPackageOutputs");
            var baseline = PackageOutputBytesSnapshot.Capture();
            MutateGeneratedInputsBeforeVendorize("AttachedVendorize_Rollback_RestoresPackageOutputs_AddedParam");

            using (ASMLiteLifecycleTransactionService.PushFailurePointForTesting(ASMLiteLifecycleTransactionTestFailurePoint.AfterLiveFullControllerRetarget))
            {
                var result = ASMLiteLifecycleTransactionService.ExecuteAttachedVendorize(_ctx.Comp, _ctx.AvDesc);
                Assert.IsFalse(result.Success,
                    "AttachedVendorize_Rollback_RestoresPackageOutputs: vendorize should fail closed when failure injection triggers after live retarget.");
                Assert.IsTrue(result.RollbackAttempted,
                    "AttachedVendorize_Rollback_RestoresPackageOutputs: vendorize should attempt rollback after live retarget failure.");
                Assert.IsTrue(result.RollbackSucceeded,
                    "AttachedVendorize_Rollback_RestoresPackageOutputs: vendorize rollback should restore package-managed references after live retarget failure.");
            }

            baseline.AssertMatches("AttachedVendorize_Rollback_RestoresPackageOutputs");
        }
    }
}
