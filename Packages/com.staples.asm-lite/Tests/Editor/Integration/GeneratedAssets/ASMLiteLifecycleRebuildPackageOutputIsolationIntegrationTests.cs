using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using VRC.SDK3.Avatars.ScriptableObjects;
using ASMLite.Editor;

namespace ASMLite.Tests.Editor
{
    [TestFixture]
    [Category("Headless")]
    [Category("Integration")]
    public class ASMLiteLifecycleRebuildPackageOutputIsolationIntegrationTests : ASMLitePackageOutputIsolationIntegrationTestBase
    {
        [TestCase("Rebuild", false, false)]
        [TestCase("Rebuild", true, true)]
        [TestCase("Vendorize", false, false)]
        [TestCase("Vendorize", true, true)]
        [TestCase("Build", false, true)]
        [TestCase("Build", true, true)]
        public void FailedGeneration_RestoresIndependentFullControllerReferences(string operation, bool nullReferences, bool earlyFailure)
        {
            PreparePackageManagedAvatarForVendorize("IndependentReferenceRollback");
            var vf = ASMLiteTestFixtures.FindLiveVrcFuryComponent(_ctx.Comp.gameObject);
            Assert.IsNotNull(vf);
            var controller = ASMLiteTestFixtures.ReadSerializedObjectReference(vf, ASMLiteDriftProbe.ControllerObjectRefPath).Reference;
            var menu = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(ASMLiteAssetPaths.Menu);
            var parameters = AssetDatabase.LoadAssetAtPath<VRCExpressionParameters>(ASMLiteAssetPaths.ExprParams);
            Assert.IsNotNull(controller);
            Assert.IsNotNull(menu);
            Assert.IsNotNull(parameters);
            var expected = new UnityEngine.Object[] { nullReferences ? null : controller, menu, nullReferences ? null : parameters };
            var serializedVf = new SerializedObject(vf);
            string[][] referencePaths =
            {
                new[] { ASMLiteDriftProbe.ControllerObjectRefPath, ASMLiteDriftProbe.ControllerMirrorPath },
                new[] { ASMLiteDriftProbe.MenuObjectRefPath, ASMLiteDriftProbe.MenuMirrorPath },
                new[] { ASMLiteDriftProbe.ParametersObjectRefPath, ASMLiteDriftProbe.ParametersMirrorPath },
            };
            for (int i = 0; i < referencePaths.Length; i++)
                foreach (string path in referencePaths[i])
                {
                    var property = serializedVf.FindProperty(path);
                    Assert.IsNotNull(property, "The native FullController schema must contain the seeded reference field.");
                    property.objectReferenceValue = expected[i];
                }
            serializedVf.ApplyModifiedPropertiesWithoutUndo();
            Assert.AreNotEqual(AssetDatabase.GetAssetPath(menu),
                Path.GetDirectoryName(AssetDatabase.GetAssetPath(controller)).Replace('\\', '/') + "/" + Path.GetFileName(ASMLiteAssetPaths.Menu),
                "The regression must seed independently routed live assets.");
            var oldMenu = _ctx.AvDesc.expressionsMenu;
            var oldParameters = _ctx.AvDesc.expressionParameters;
            var oldFx = _ctx.AvDesc.baseAnimationLayers[FindFxLayerIndex(_ctx.AvDesc)].animatorController;
            var baseline = PackageOutputBytesSnapshot.Capture();
            MutateGeneratedInputsBeforeVendorize("IndependentReferenceRollback_NewParam");

            if (earlyFailure && operation != "Build")
            {
                LogAssert.Expect(LogType.Error, "[ASM-Lite] Vendorized mirror staging threw an exception.");
                if (operation == "Rebuild")
                    LogAssert.Expect(LogType.Error, new Regex("BUILD-302.*Vendorized mirror staging threw an exception"));
            }
            using (ASMLiteGeneratedAssetMirrorService.PushFailurePointForTesting(earlyFailure
                ? ASMLiteGeneratedAssetMirrorTestFailurePoint.DuringStagedCopy
                : ASMLiteGeneratedAssetMirrorTestFailurePoint.None))
            using (ASMLiteLifecycleTransactionService.PushFailurePointForTesting(operation == "Vendorize" && !earlyFailure
                ? ASMLiteLifecycleTransactionTestFailurePoint.AfterLiveFullControllerRetarget
                : ASMLiteLifecycleTransactionTestFailurePoint.None))
            {
                if (operation == "Rebuild")
                {
                    using (ASMLiteGeneratedAssetMirrorService.PushFailurePointForTesting(earlyFailure
                        ? ASMLiteGeneratedAssetMirrorTestFailurePoint.DuringStagedCopy
                        : ASMLiteGeneratedAssetMirrorTestFailurePoint.BeforeFinalize))
                        Assert.IsFalse(ASMLiteLifecycleTransactionService.ExecuteRebuild(_ctx.Comp, _ctx.AvDesc).Completed);
                }
                else if (operation == "Vendorize")
                    Assert.IsFalse(ASMLiteLifecycleTransactionService.ExecuteAttachedVendorize(_ctx.Comp, _ctx.AvDesc).Success);
                else
                    Assert.IsFalse(ASMLiteBuilder.TryBuildWithDiagnostics(_ctx.Comp, out _).Success);
            }

            vf = ASMLiteTestFixtures.FindLiveVrcFuryComponent(_ctx.Comp.gameObject);
            var actual = new[]
            {
                ASMLiteTestFixtures.ReadSerializedObjectReference(vf, ASMLiteDriftProbe.ControllerObjectRefPath).Reference,
                ASMLiteTestFixtures.ReadSerializedObjectReference(vf, ASMLiteDriftProbe.MenuObjectRefPath).Reference,
                ASMLiteTestFixtures.ReadSerializedObjectReferenceFromAnyPath(vf, ASMLiteDriftProbe.ParametersObjectRefPath,
                    ASMLiteDriftProbe.ParameterObjectRefPath, ASMLiteDriftProbe.ParameterLegacyObjectRefPath).Reference,
            };
            CollectionAssert.AreEqual(expected, actual,
                "Failed generation must restore each admitted live reference independently, including explicit nulls.");
            for (int i = 0; i < referencePaths.Length; i++)
                Assert.AreEqual(expected[i], ASMLiteTestFixtures.ReadSerializedObjectReference(vf, referencePaths[i][1]).Reference);
            Assert.AreEqual(oldMenu, _ctx.AvDesc.expressionsMenu);
            Assert.AreEqual(oldParameters, _ctx.AvDesc.expressionParameters);
            Assert.AreEqual(oldFx, _ctx.AvDesc.baseAnimationLayers[FindFxLayerIndex(_ctx.AvDesc)].animatorController);
            baseline.AssertMatches("Independent reference rollback");
        }

        [Test]
        public void LifecycleRebuild_StagesAvatarLocalGeneratedAssets_AndRestoresPackageOutputs()
        {
            const string aid = "LifecycleRebuild_Isolated";
            PreparePackageManagedAvatarForVendorize(aid);
            var baseline = PackageOutputBytesSnapshot.Capture();
            MutateGeneratedInputsBeforeVendorize(aid + "_AddedParam");

            var result = ASMLiteLifecycleTransactionService.ExecuteRebuild(_ctx.Comp, _ctx.AvDesc);

            Assert.IsTrue(result.Completed, "Direct lifecycle rebuild should finish successfully.");
            Assert.IsNull(result.Exception);
            Assert.GreaterOrEqual(result.DiscoveredParamCount, 0);
            Assert.IsTrue(_ctx.Comp.useVendorizedGeneratedAssets);
            Assert.IsTrue(AssetDatabase.IsValidFolder(_ctx.Comp.vendorizedGeneratedAssetsPath));
            AssertDescriptorGeneratedAssetReferencesUnderPrefix(_ctx.Comp.vendorizedGeneratedAssetsPath, aid);
            AssertLiveFullControllerReferencesUnderPrefix(_ctx.Comp.vendorizedGeneratedAssetsPath, aid);
            baseline.AssertMatches(aid);
        }

        [Test]
        public void LifecycleRebuild_ValidationFailure_RestoresPackageOutputs_WithoutBuildCountOrException()
        {
            const string aid = "LifecycleRebuild_ValidationFailure";
            PreparePackageManagedAvatarForVendorize(aid);
            AddLegacyGeneratedRemnantsToPackageManagedGeneratedOutputs(aid);
            var baseline = PackageOutputBytesSnapshot.Capture();
            _ctx.Comp.slotCount = 0;
            LogAssert.Expect(LogType.Error,
                "[ASM-Lite] BUILD-305: [ASM-Lite] Select an avatar and a preset count between 1 and 8. Context: 'expressionParameters'. Remediation: Assign readable parameter assets and resolve name/type conflicts before generation.");

            var result = ASMLiteLifecycleTransactionService.ExecuteRebuild(_ctx.Comp, _ctx.AvDesc);

            Assert.IsFalse(result.Completed);
            Assert.AreEqual(-1, result.DiscoveredParamCount);
            Assert.IsNull(result.Exception, "Build validation failure should keep the log-and-return path, not trigger the build-error dialog.");
            Assert.IsFalse(_ctx.Comp.useVendorizedGeneratedAssets);
            Assert.IsTrue(string.IsNullOrEmpty(_ctx.Comp.vendorizedGeneratedAssetsPath));
            baseline.AssertMatches(aid);
        }

        [Test]
        public void LifecycleRebuild_LateFailure_RestoresIdentityAndReferences_AndRetainsBuildCount()
        {
            const string aid = "LifecycleRebuild_LateFailure";
            PreparePackageManagedAvatarForVendorize(aid);
            Assert.IsTrue(ASMLiteLifecycleTransactionService.ExecuteAttachedVendorize(_ctx.Comp, _ctx.AvDesc).Success);
            string previousPath = _ctx.Comp.vendorizedGeneratedAssetsPath;
            var oldMenu = _ctx.AvDesc.expressionsMenu;
            var oldParameters = _ctx.AvDesc.expressionParameters;
            var oldFx = _ctx.AvDesc.baseAnimationLayers[FindFxLayerIndex(_ctx.AvDesc)].animatorController;
            string menuPath = AssetDatabase.GetAssetPath(oldMenu);
            string menuGuid = AssetDatabase.AssetPathToGUID(menuPath);
            byte[] menuBytes = File.ReadAllBytes(Path.GetFullPath(menuPath));
            var baseline = PackageOutputBytesSnapshot.Capture();
            MutateGeneratedInputsBeforeVendorize(aid + "_AddedParam");

            ASMLiteRebuildResult result;
            using (ASMLiteGeneratedAssetMirrorService.PushFailurePointForTesting(ASMLiteGeneratedAssetMirrorTestFailurePoint.BeforeFinalize))
                result = ASMLiteLifecycleTransactionService.ExecuteRebuild(_ctx.Comp, _ctx.AvDesc);

            Assert.IsFalse(result.Completed);
            Assert.IsInstanceOf<InvalidOperationException>(result.Exception);
            StringAssert.Contains("Injected failure before mirror finalization", result.Exception.Message);
            Assert.GreaterOrEqual(result.DiscoveredParamCount, 0, "A later failure must not erase the successful build count.");
            Assert.IsTrue(_ctx.Comp.useVendorizedGeneratedAssets);
            Assert.AreEqual(previousPath, _ctx.Comp.vendorizedGeneratedAssetsPath);
            Assert.AreEqual(oldMenu, _ctx.AvDesc.expressionsMenu);
            Assert.AreEqual(oldParameters, _ctx.AvDesc.expressionParameters);
            Assert.AreEqual(oldFx, _ctx.AvDesc.baseAnimationLayers[FindFxLayerIndex(_ctx.AvDesc)].animatorController);
            Assert.AreEqual(menuGuid, AssetDatabase.AssetPathToGUID(menuPath));
            CollectionAssert.AreEqual(menuBytes, File.ReadAllBytes(Path.GetFullPath(menuPath)));
            AssertDescriptorGeneratedAssetReferencesUnderPrefix(previousPath, aid);
            AssertLiveFullControllerReferencesUnderPrefix(previousPath, aid);
            baseline.AssertMatches(aid);
        }

        [Test]
        public void LifecycleRebuild_NoStaging_KeepsPackageManagedDelivery()
        {
            const string aid = "LifecycleRebuild_NoStaging";
            PreparePackageManagedAvatarForVendorize(aid);
            string controllerPath = Path.GetFullPath(ASMLiteAssetPaths.FXController);
            byte[] controllerBefore = File.ReadAllBytes(controllerPath);
            MutateGeneratedInputsBeforeVendorize(aid + "_AddedParam");

            var result = ASMLiteLifecycleTransactionService.ExecuteRebuild(_ctx.Comp, _ctx.AvDesc, stagePackageManagedGeneratedAssets: false);

            Assert.IsTrue(result.Completed);
            Assert.IsNull(result.Exception);
            Assert.GreaterOrEqual(result.DiscoveredParamCount, 0);
            Assert.IsFalse(_ctx.Comp.useVendorizedGeneratedAssets);
            Assert.IsTrue(string.IsNullOrEmpty(_ctx.Comp.vendorizedGeneratedAssetsPath));
            CollectionAssert.AreEqual(controllerBefore, File.ReadAllBytes(controllerPath), "Ordinary rebuilds must leave package templates read-only.");
            string generatedDir = ASMLiteAssetPaths.ResolveGeneratedDirectory(_ctx.Comp);
            AssertDescriptorGeneratedAssetReferencesUnderPrefix(generatedDir, aid);
            AssertLiveFullControllerReferencesUnderPrefix(generatedDir, aid);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void LifecycleRebuild_PackageRestoreFailureAfterStaging_RestoresBothGraphsAndOriginalState(bool vendorized)
        {
            const string aid = "LifecycleRebuild_RestoreFailureAfterStaging";
            PreparePackageManagedAvatarForVendorize(aid);
            string mirrorDir;
            if (vendorized)
            {
                var vendorize = ASMLiteLifecycleTransactionService.ExecuteAttachedVendorize(_ctx.Comp, _ctx.AvDesc);
                Assert.IsTrue(vendorize.Success, vendorize.ToLogString());
                mirrorDir = _ctx.Comp.vendorizedGeneratedAssetsPath;
            }
            else
            {
                // A package-managed avatar can still have an unreferenced prior delivery mirror.
                var priorMirror = ASMLiteGeneratedAssetMirrorService.StageVendorizedMirror(
                    _ctx.AvDesc, ASMLiteAssetPaths.ResolveGeneratedDirectory(_ctx.Comp));
                Assert.IsTrue(priorMirror.Success, priorMirror.ToLogString());
                Assert.IsTrue(ASMLiteGeneratedAssetMirrorService.FinalizeVendorizedMirror(priorMirror).Success);
                mirrorDir = priorMirror.TargetPath;
            }

            string workingDir = ASMLiteAssetPaths.ResolveGeneratedDirectory(_ctx.Comp);
            string previousPath = _ctx.Comp.vendorizedGeneratedAssetsPath;
            var graphFiles = new[] { workingDir, mirrorDir }
                .SelectMany(dir => Directory.GetFiles(Path.GetFullPath(dir), "*", SearchOption.AllDirectories)
                    .Append(Path.GetFullPath(dir + ".meta")))
                .ToDictionary(path => path, File.ReadAllBytes);
            var graphGuids = new[] { workingDir, mirrorDir }
                .SelectMany(dir => AssetDatabase.FindAssets(string.Empty, new[] { dir }))
                .ToDictionary(AssetDatabase.GUIDToAssetPath, guid => guid);
            string oldMirrorMenuGuid = AssetDatabase.AssetPathToGUID(mirrorDir + "/" + Path.GetFileName(ASMLiteAssetPaths.Menu));
            string oldWorkingMenuGuid = AssetDatabase.AssetPathToGUID(workingDir + "/" + Path.GetFileName(ASMLiteAssetPaths.Menu));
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
            Assert.IsTrue(liveBefore.All(reference => reference != null));
            var baseline = PackageOutputBytesSnapshot.Capture();
            MutateGeneratedInputsBeforeVendorize(aid + "_AddedParam");

            bool injected = false;
            bool stagedReferencesObserved = false;
            bool mirrorBackupObserved = false;
            bool workingBackupObserved = false;
            var logs = new List<string>();
            Application.LogCallback record = (message, stack, type) => logs.Add(message);
            LogAssert.Expect(LogType.Error, new Regex(@"^\[ASM-Lite\] Failed to restore package generated outputs after rebuild\..*Injected post-staging package restore failure.*$"));
            ASMLiteRebuildResult result;
            Application.logMessageReceived += record;
            try
            {
                using (ASMLitePackageGeneratedOutputSnapshot.PushRestorePhaseForTesting(phase =>
                {
                    if (phase != "replacement-deleted" || injected)
                        return;
                    injected = true;
                    stagedReferencesObserved = AssetDatabase.GetAssetPath(_ctx.AvDesc.expressionsMenu) == mirrorDir + "/" + Path.GetFileName(ASMLiteAssetPaths.Menu)
                        && readLiveReferences().All(reference => AssetDatabase.GetAssetPath(reference).StartsWith(mirrorDir + "/", StringComparison.Ordinal));
                    mirrorBackupObserved = AssetDatabase.GUIDToAssetPath(oldMirrorMenuGuid).Contains("GeneratedAssets__backup__");
                    workingBackupObserved = AssetDatabase.GUIDToAssetPath(oldWorkingMenuGuid).Contains("GeneratedAssets__backup__");
                    throw new IOException("Injected post-staging package restore failure.");
                }))
                    result = ASMLiteLifecycleTransactionService.ExecuteRebuild(_ctx.Comp, _ctx.AvDesc);
            }
            finally
            {
                Application.logMessageReceived -= record;
            }

            Assert.IsTrue(injected, "Exercise package restoration, not the earlier BeforeFinalize failure seam.");
            Assert.IsTrue(stagedReferencesObserved, "Descriptor and live references must reach the replacement mirror before restoration fails.");
            Assert.IsTrue(mirrorBackupObserved, "The original mirror identities must remain recoverable until package restoration succeeds.");
            Assert.IsTrue(workingBackupObserved, "The original working graph must remain recoverable at the same boundary.");
            Assert.IsFalse(result.Completed);
            Assert.IsNull(result.Exception, "Package restore failure keeps the existing log-and-return path.");
            Assert.GreaterOrEqual(result.DiscoveredParamCount, 0, "Do not erase a successful build count on restoration failure.");
            Assert.AreEqual(vendorized, _ctx.Comp.useVendorizedGeneratedAssets);
            Assert.AreEqual(previousPath, _ctx.Comp.vendorizedGeneratedAssetsPath);
            Assert.AreEqual(oldMenu, _ctx.AvDesc.expressionsMenu);
            Assert.AreEqual(oldParameters, _ctx.AvDesc.expressionParameters);
            Assert.AreEqual(oldFx, _ctx.AvDesc.baseAnimationLayers[FindFxLayerIndex(_ctx.AvDesc)].animatorController);
            CollectionAssert.AreEqual(liveBefore, readLiveReferences(), "Restore the actual pre-action FullController references, not a guessed common prefix.");
            foreach (var asset in graphGuids)
                Assert.AreEqual(asset.Value, AssetDatabase.AssetPathToGUID(asset.Key), "Restore each original working and delivery asset GUID: " + asset.Key);
            CollectionAssert.AreEquivalent(graphFiles.Keys, new[] { workingDir, mirrorDir }
                .SelectMany(dir => Directory.GetFiles(Path.GetFullPath(dir), "*", SearchOption.AllDirectories)
                    .Append(Path.GetFullPath(dir + ".meta"))), "Rollback must restore the original graph file set.");
            foreach (var file in graphFiles)
                CollectionAssert.AreEqual(file.Value, File.ReadAllBytes(file.Key), "Restore original graph bytes and metadata: " + file.Key);
            baseline.AssertMatches(aid);

            var recovery = logs.Select(message => Regex.Match(message, @"Verified recovery copies retained at '([^']+)'")).FirstOrDefault(match => match.Success);
            Assert.IsNotNull(recovery, "The package restore diagnostic must identify the retained recovery directory.");
            string recoveryDir = recovery.Groups[1].Value;
            Assert.IsTrue(Directory.Exists(recoveryDir), recoveryDir);
            Assert.IsTrue(File.Exists(Path.Combine(recoveryDir, "RECOVERY.txt")));
            Assert.IsTrue(File.Exists(Path.Combine(recoveryDir, "captured-baseline", "roots.txt")));
            Assert.IsTrue(File.Exists(Path.Combine(recoveryDir, "pre-restore", "roots.txt")));
            Assert.IsFalse(logs.Any(message => message.Contains("Vendorized payload sync complete")
                || message.Contains("Package-managed rebuild staged generated assets")), "An incomplete operation must not log commit success.");
        }

        [Test]
        public void LifecycleRebuild_CleanupFailureAfterCommit_RetainsMirrorWithoutRollback()
        {
            const string aid = "LifecycleRebuild_CommittedCleanupFailure";
            PreparePackageManagedAvatarForVendorize(aid);
            Assert.IsTrue(ASMLiteLifecycleTransactionService.ExecuteAttachedVendorize(_ctx.Comp, _ctx.AvDesc).Success);
            string mirrorDir = _ctx.Comp.vendorizedGeneratedAssetsPath;
            string menuPath = mirrorDir + "/" + Path.GetFileName(ASMLiteAssetPaths.Menu);
            string oldGuid = AssetDatabase.AssetPathToGUID(menuPath);
            byte[] oldBytes = File.ReadAllBytes(Path.GetFullPath(menuPath));
            var baseline = PackageOutputBytesSnapshot.Capture();
            MutateGeneratedInputsBeforeVendorize(aid + "_AddedParam");
            var logs = new List<string>();
            Application.LogCallback record = (message, stack, type) => logs.Add(message);
            IDisposable cleanupFailure = null;
            LogAssert.Expect(LogType.Warning, new Regex(@"Rebuild committed; recovery backup cleanup incomplete at 'Assets/ASM-Lite/[^']+/GeneratedAssets__backup__[a-f0-9]{8}'\..*Injected failure before mirror finalization"));
            ASMLiteRebuildResult result;
            Application.logMessageReceived += record;
            try
            {
                // Enable the existing seam only after its non-destructive pre-commit check passed.
                using (ASMLitePackageGeneratedOutputSnapshot.PushRestorePhaseForTesting(phase =>
                {
                    if (phase == "prepared" && cleanupFailure == null)
                        cleanupFailure = ASMLiteGeneratedAssetMirrorService.PushFailurePointForTesting(ASMLiteGeneratedAssetMirrorTestFailurePoint.BeforeFinalize);
                }))
                    result = ASMLiteLifecycleTransactionService.ExecuteRebuild(_ctx.Comp, _ctx.AvDesc);
            }
            finally
            {
                cleanupFailure?.Dispose();
                Application.logMessageReceived -= record;
            }

            Assert.IsTrue(result.Completed, "Backup cleanup failure must not undo an already verified commit.");
            Assert.IsNull(result.Exception);
            Assert.IsTrue(_ctx.Comp.useVendorizedGeneratedAssets);
            Assert.AreEqual(mirrorDir, _ctx.Comp.vendorizedGeneratedAssetsPath);
            Assert.AreNotEqual(oldGuid, AssetDatabase.AssetPathToGUID(menuPath));
            AssertDescriptorGeneratedAssetReferencesUnderPrefix(mirrorDir, aid);
            AssertLiveFullControllerReferencesUnderPrefix(mirrorDir, aid);
            string retainedMenu = AssetDatabase.GUIDToAssetPath(oldGuid);
            StringAssert.Contains("GeneratedAssets__backup__", retainedMenu);
            CollectionAssert.AreEqual(oldBytes, File.ReadAllBytes(Path.GetFullPath(retainedMenu)));
            string recoveryDir = Path.GetDirectoryName(retainedMenu).Replace('\\', '/');
            Assert.IsTrue(logs.Any(message => message.Contains(recoveryDir)), "Identify the retained mirror recovery material, not an impossible rollback.");
            baseline.AssertMatches(aid);
        }

        [Test]
        public void LifecycleRebuild_PackageRestoreFailure_TakesPrecedenceOverRebuildException()
        {
            const string aid = "LifecycleRebuild_RestoreFailure";
            PreparePackageManagedAvatarForVendorize(aid);
            Assert.IsTrue(ASMLiteLifecycleTransactionService.ExecuteAttachedVendorize(_ctx.Comp, _ctx.AvDesc).Success);
            string previousPath = _ctx.Comp.vendorizedGeneratedAssetsPath;
            LogAssert.Expect(LogType.Error, new Regex(@"^\[ASM-Lite\] Failed to restore package generated outputs after rebuild\..*Injected package restore failure\.$"));

            ASMLiteRebuildResult result;
            using (ASMLiteGeneratedAssetMirrorService.PushFailurePointForTesting(ASMLiteGeneratedAssetMirrorTestFailurePoint.BeforeFinalize))
            using (ASMLitePackageGeneratedOutputSnapshot.PushRestoreFailureForTesting("Injected package restore failure."))
                result = ASMLiteLifecycleTransactionService.ExecuteRebuild(_ctx.Comp, _ctx.AvDesc);

            Assert.IsFalse(result.Completed);
            Assert.IsNull(result.Exception, "Package restore failure should retain its existing log-and-return path, not trigger the build-error dialog.");
            Assert.GreaterOrEqual(result.DiscoveredParamCount, 0);
            Assert.AreEqual(previousPath, _ctx.Comp.vendorizedGeneratedAssetsPath);
            AssertDescriptorGeneratedAssetReferencesUnderPrefix(previousPath, aid);
            AssertLiveFullControllerReferencesUnderPrefix(previousPath, aid);
        }
    }
}
