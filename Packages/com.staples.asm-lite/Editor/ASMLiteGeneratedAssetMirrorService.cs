using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace ASMLite.Editor
{
    internal enum ASMLiteGeneratedAssetMirrorOperation
    {
        None = 0,
        StageVendorizedMirror = 1,
        RetargetAvatarToVendorized = 2,
        RestoreAvatarToPackageManaged = 3,
        BackupVendorizedFolderForDelete = 5,
        FinalizeVendorizedMirror = 6,
        FinalizeVendorizedFolderDelete = 7,
        RollbackVendorizedMirror = 8,
        RollbackVendorizedFolderDelete = 9,
    }

    internal enum ASMLiteGeneratedAssetMirrorStage
    {
        None = 0,
        Preflight = 1,
        Execute = 2,
        Verify = 3,
        Rollback = 4,
    }

    [Flags]
    internal enum ASMLiteGeneratedAssetMirrorTestFailurePoint
    {
        None = 0,
        AfterStagedCopy = 1,
        DuringVendorizedFolderDelete = 2,
        BeforeFinalize = 4,
        DuringMirrorRollback = 8,
        DuringStagedCopy = 16,
    }

    internal sealed class ASMLiteGeneratedAssetMirrorResult
    {
        internal ASMLiteGeneratedAssetMirrorResult(
            bool success,
            ASMLiteGeneratedAssetMirrorOperation operation,
            ASMLiteGeneratedAssetMirrorStage failedStage,
            bool rollbackAttempted,
            bool rollbackSucceeded,
            string sourcePath,
            string targetPath,
            string stagingPath,
            string backupPath,
            int assetCount,
            string message,
            string contextPath,
            string remediation,
            VRCAvatarDescriptor owner = null)
        {
            Success = success;
            Operation = operation;
            FailedStage = failedStage;
            RollbackAttempted = rollbackAttempted;
            RollbackSucceeded = rollbackSucceeded;
            SourcePath = sourcePath ?? string.Empty;
            TargetPath = targetPath ?? string.Empty;
            StagingPath = stagingPath ?? string.Empty;
            BackupPath = backupPath ?? string.Empty;
            AssetCount = assetCount;
            Message = message ?? string.Empty;
            ContextPath = contextPath ?? string.Empty;
            Remediation = remediation ?? string.Empty;
            Owner = owner;
        }

        internal bool Success { get; }
        internal ASMLiteGeneratedAssetMirrorOperation Operation { get; }
        internal ASMLiteGeneratedAssetMirrorStage FailedStage { get; }
        internal bool RollbackAttempted { get; }
        internal bool RollbackSucceeded { get; }
        internal string SourcePath { get; }
        internal string TargetPath { get; }
        internal string StagingPath { get; }
        internal string BackupPath { get; }
        internal int AssetCount { get; }
        internal string Message { get; }
        internal string ContextPath { get; }
        internal string Remediation { get; }
        internal VRCAvatarDescriptor Owner { get; }

        internal static ASMLiteGeneratedAssetMirrorResult Pass(
            ASMLiteGeneratedAssetMirrorOperation operation,
            string sourcePath,
            string targetPath,
            string stagingPath,
            string backupPath,
            int assetCount,
            string message,
            VRCAvatarDescriptor owner = null)
        {
            return new ASMLiteGeneratedAssetMirrorResult(
                success: true,
                operation: operation,
                failedStage: ASMLiteGeneratedAssetMirrorStage.None,
                rollbackAttempted: false,
                rollbackSucceeded: false,
                sourcePath: sourcePath,
                targetPath: targetPath,
                stagingPath: stagingPath,
                backupPath: backupPath,
                assetCount: assetCount,
                message: message,
                contextPath: string.Empty,
                remediation: string.Empty,
                owner: owner);
        }

        internal static ASMLiteGeneratedAssetMirrorResult Fail(
            ASMLiteGeneratedAssetMirrorOperation operation,
            ASMLiteGeneratedAssetMirrorStage failedStage,
            string sourcePath,
            string targetPath,
            string stagingPath,
            string backupPath,
            int assetCount,
            string message,
            string contextPath,
            string remediation,
            bool rollbackAttempted = false,
            bool rollbackSucceeded = false)
        {
            return new ASMLiteGeneratedAssetMirrorResult(
                success: false,
                operation: operation,
                failedStage: failedStage,
                rollbackAttempted: rollbackAttempted,
                rollbackSucceeded: rollbackSucceeded,
                sourcePath: sourcePath,
                targetPath: targetPath,
                stagingPath: stagingPath,
                backupPath: backupPath,
                assetCount: assetCount,
                message: message,
                contextPath: contextPath,
                remediation: remediation);
        }

        internal string ToLogString()
        {
            if (Success)
                return Message;

            string log = Message;
            if (!string.IsNullOrWhiteSpace(BackupPath))
                log += $" Recovery backup: '{BackupPath}'.";
            if (!string.IsNullOrWhiteSpace(ContextPath))
                log += $" Context: '{ContextPath}'.";
            if (!string.IsNullOrWhiteSpace(Remediation))
                log += $" Remediation: {Remediation}";
            return log;
        }
    }

    internal static class ASMLiteGeneratedAssetMirrorService
    {
        private static ASMLiteGeneratedAssetMirrorTestFailurePoint s_testFailurePoint;
        private static readonly HashSet<GameObject> s_unsavedOwners = new HashSet<GameObject>();

        internal static IDisposable PushFailurePointForTesting(ASMLiteGeneratedAssetMirrorTestFailurePoint failurePoint)
        {
            var previous = s_testFailurePoint;
            s_testFailurePoint = failurePoint;
            return new ScopedFailurePoint(() => s_testFailurePoint = previous);
        }

        internal static string ResolveAvatarWorkingDirectory(VRCAvatarDescriptor avatar)
        {
            return ASMLiteGeneratedOwnershipPolicy.VendorizedGeneratedAssetsRoot + "/"
                + BuildVendorizeAvatarFolderKey(avatar) + "/WorkingAssets";
        }

        // 1.1.0 copied every generated menu but left the edges pointing at package assets.
        // This is evidence for a reversible upgrade only, never authority to delete the old tree.
        private const string LegacyBackupPrefix = "GeneratedAssets__legacy__";

        // sourceDir is ResolveGeneratedDirectory's choice of an owned working graph or the package seed.
        internal static string ResolvePriorParameters(ASMLiteComponent component, string sourceDir)
        {
            if (component == null) return null;

            bool fromSeed = sourceDir == ASMLiteAssetPaths.GeneratedDir;
            if (component.useVendorizedGeneratedAssets
                && ASMLiteFullControllerWiring.TryCaptureLiveFullControllerReferenceSnapshot(
                    component, "Backup continuity", out var references).Success)
            {
                var source = ResolveRebuildSource(component, references);
                if (source.HasValue)
                {
                    string folder = component.vendorizedGeneratedAssetsPath;
                    var root = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(source.Value.MenuAssetPath);
                    // A verified 1.1 delivery may contain backups absent from a newer working graph.
                    if (MatchesLegacyMenu(Path.GetFileName(ASMLiteAssetPaths.Menu), root)
                        ? IsOwnedVendorizedPayload(folder, legacyLayout: true)
                        : fromSeed && IsOwnedVendorizedPayload(folder))
                        return source.Value.ParametersAssetPath;
                }
            }

            return fromSeed ? null : ASMLiteAssetPaths.InGeneratedDirectory(sourceDir, ASMLiteAssetPaths.ExprParams);
        }

        // 1.1.0 rewrote the shipped prefab. Replacing it can orphan the scene's overrides
        // under the previous FullController RID. Recover only a complete, consistent set;
        // the actual live snapshot remains the rollback baseline.
        internal static ASMLiteFullControllerReferenceSnapshot? ResolveRebuildSource(
            ASMLiteComponent component, ASMLiteFullControllerReferenceSnapshot live)
        {
            string folder = component.vendorizedGeneratedAssetsPath;
            if (!component.useVendorizedGeneratedAssets || string.IsNullOrEmpty(folder)
                || live.ControllersArraySize != 1 || live.MenusArraySize != 1 || live.ParametersArraySize != 1)
                return null;

            var avatar = component.GetComponentInParent<VRCAvatarDescriptor>(true);
            if (avatar == null || folder != ASMLiteGeneratedOwnershipPolicy.VendorizedGeneratedAssetsRoot + "/"
                + BuildVendorizeAvatarFolderKey(avatar) + "/GeneratedAssets")
                return null;

            string fx = ASMLiteAssetPaths.InGeneratedDirectory(folder, ASMLiteAssetPaths.FXController);
            string menu = ASMLiteAssetPaths.InGeneratedDirectory(folder, ASMLiteAssetPaths.Menu);
            string parameters = ASMLiteAssetPaths.InGeneratedDirectory(folder, ASMLiteAssetPaths.ExprParams);
            if (live.ControllerAssetPath == fx && live.MenuAssetPath == menu && live.ParametersAssetPath == parameters)
                return live;
            if (live.ControllerAssetPath != ASMLiteAssetPaths.FXController || live.MenuAssetPath != ASMLiteAssetPaths.Menu
                || live.ParametersAssetPath != ASMLiteAssetPaths.ExprParams
                || PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(component) != ASMLiteAssetPaths.Prefab)
                return null;

            var original = PrefabUtility.GetCorrespondingObjectFromSource(component);
            if (original == null) return null;
            var controller = original.GetComponents<MonoBehaviour>().FirstOrDefault(m => m != null && m.GetType().FullName == "VF.Model.VRCFury");
            var overrides = PrefabUtility.GetPropertyModifications(component.gameObject);
            if (controller == null || overrides == null) return null;

            string prefix = null;
            var required = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [ASMLiteDriftProbe.ControllerObjectRefPath] = fx, [ASMLiteDriftProbe.ControllerMirrorPath] = fx,
                [ASMLiteDriftProbe.MenuObjectRefPath] = menu, [ASMLiteDriftProbe.MenuMirrorPath] = menu,
                [ASMLiteDriftProbe.ParametersObjectRefPath] = parameters, [ASMLiteDriftProbe.ParametersMirrorPath] = parameters
            };
            foreach (var change in overrides)
            {
                if (change.target != controller || !change.propertyPath.StartsWith("managedReferences[", StringComparison.Ordinal)
                    || !change.propertyPath.EndsWith(".objRef", StringComparison.Ordinal)) continue;
                int end = change.propertyPath.IndexOf(']');
                if (end < 0) return null;
                string group = change.propertyPath.Substring(0, end + 1);
                if (prefix != null && prefix != group) return null;
                prefix = group;
                string key = "content" + change.propertyPath.Substring(end + 1);
                if (!required.TryGetValue(key, out string expected) || AssetDatabase.GetAssetPath(change.objectReference) != expected)
                    return null;
                required.Remove(key);
            }
            if (required.Count != 0) return null;
            return new ASMLiteFullControllerReferenceSnapshot(fx, menu, parameters, fx, menu, parameters, 1, 1, 1);
        }

        private static bool IsLegacyDelivery(VRCAvatarDescriptor avatar, string folder,
            ASMLiteFullControllerReferenceSnapshot references)
        {
            return folder == ASMLiteGeneratedOwnershipPolicy.VendorizedGeneratedAssetsRoot + "/"
                    + BuildVendorizeAvatarFolderKey(avatar) + "/GeneratedAssets"
                && references.ControllersArraySize == 1 && references.MenusArraySize == 1 && references.ParametersArraySize == 1
                && references.ControllerAssetPath == ASMLiteAssetPaths.InGeneratedDirectory(folder, ASMLiteAssetPaths.FXController)
                && references.MenuAssetPath == ASMLiteAssetPaths.InGeneratedDirectory(folder, ASMLiteAssetPaths.Menu)
                && references.ParametersAssetPath == ASMLiteAssetPaths.InGeneratedDirectory(folder, ASMLiteAssetPaths.ExprParams)
                && IsOwnedVendorizedPayload(folder, legacyLayout: true);
        }

        internal static ASMLiteGeneratedAssetMirrorResult StageVendorizedMirror(
            VRCAvatarDescriptor avatar,
            string sourceDir = null,
            Action<string> populate = null,
            bool workingAssets = false,
            ASMLiteFullControllerReferenceSnapshot? rebuildSource = null)
        {
            string sourcePrefix = NormalizeAssetPath(sourceDir ?? ASMLiteAssetPaths.GeneratedDir);
            if (avatar == null)
            {
                return ASMLiteGeneratedAssetMirrorResult.Fail(
                    operation: ASMLiteGeneratedAssetMirrorOperation.StageVendorizedMirror,
                    failedStage: ASMLiteGeneratedAssetMirrorStage.Preflight,
                    sourcePath: sourcePrefix,
                    targetPath: string.Empty,
                    stagingPath: string.Empty,
                    backupPath: string.Empty,
                    assetCount: 0,
                    message: "[ASM-Lite] Vendorized mirror staging failed because the avatar descriptor was null.",
                    contextPath: "avatar",
                    remediation: "Pass a valid avatar descriptor before mirroring generated assets.");
            }

            string avatarFolder = EnsureVendorizeAvatarFolder(avatar);
            string targetDir = NormalizeAssetPath(avatarFolder + (workingAssets ? "/WorkingAssets" : "/GeneratedAssets"));
            bool upgradingLegacy = !workingAssets && rebuildSource.HasValue
                && IsLegacyDelivery(avatar, targetDir, rebuildSource.Value);
            if (AssetDatabase.IsValidFolder(targetDir) && !upgradingLegacy
                && !(workingAssets ? IsOwnedWorkingFolder(avatar, targetDir) : ValidateVendorizedFolderForDelete(avatar, targetDir).Success))
                return ASMLiteGeneratedAssetMirrorResult.Fail(
                    ASMLiteGeneratedAssetMirrorOperation.StageVendorizedMirror, ASMLiteGeneratedAssetMirrorStage.Preflight,
                    sourcePrefix, targetDir, string.Empty, string.Empty, 0,
                    "[ASM-Lite] Refusing to replace a generated folder without matching avatar and payload ownership.",
                    targetDir, "Preserve unrelated assets and restore the avatar's own generated payload before rebuilding.");
            string stagingDir = CreateUniqueFolder(avatarFolder, "GeneratedAssets__stage__");
            string backupDir = string.Empty;
            int copiedAssetCount = 0;
            bool promotionAttempted = false;

            try
            {
                if (ShouldFailForTesting(ASMLiteGeneratedAssetMirrorTestFailurePoint.DuringStagedCopy))
                    throw new IOException("Injected exception during staged copy.");
                copiedAssetCount = CopyGeneratedAssetsToFolder(sourcePrefix, stagingDir);
                if (copiedAssetCount <= 0)
                {
                    DeleteAssetIfExists(stagingDir);
                    return ASMLiteGeneratedAssetMirrorResult.Fail(
                        operation: ASMLiteGeneratedAssetMirrorOperation.StageVendorizedMirror,
                        failedStage: ASMLiteGeneratedAssetMirrorStage.Execute,
                        sourcePath: sourcePrefix,
                        targetPath: targetDir,
                        stagingPath: stagingDir,
                        backupPath: string.Empty,
                        assetCount: copiedAssetCount,
                        message: "[ASM-Lite] Vendorized mirror staging failed because no generated assets were copied into the staging folder.",
                        contextPath: sourcePrefix,
                        remediation: "Rebuild ASM-Lite generated assets before vendorizing.");
                }

                // CopyAsset gives each mirrored menu a new GUID, but its submenu
                // references still point at the package menus until retargeted.
                var stagedRootMenu = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(
                    stagingDir + "/" + Path.GetFileName(ASMLiteAssetPaths.Menu));
                if (stagedRootMenu == null)
                    throw new InvalidOperationException("Staged ASM-Lite root menu did not load.");
                var stagedMenus = new HashSet<VRCExpressionsMenu>();
                // Unused slot menus are copied too; keep their references inside the mirror.
                foreach (string guid in AssetDatabase.FindAssets("t:VRCExpressionsMenu", new[] { stagingDir }))
                {
                    string menuPath = AssetDatabase.GUIDToAssetPath(guid);
                    if (ASMLiteGeneratedOwnershipPolicy.IsGeneratedMenuAssetPath(menuPath))
                        RetargetMenuGeneratedSubmenus(AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(menuPath), sourcePrefix, stagingDir, stagedMenus, staging: true);
                }
                foreach (var menu in stagedMenus)
                {
                    if (populate == null && menu.controls.Any(control => control != null
                            && control.type == VRCExpressionsMenu.Control.ControlType.SubMenu
                            && control.subMenu == null))
                        throw new InvalidOperationException("Staged ASM-Lite menu tree contains a missing or external submenu.");
                    AssetDatabase.SaveAssetIfDirty(menu);
                }

                populate?.Invoke(stagingDir);
                AssetDatabase.SaveAssets();

                if (!VerifyGeneratedAssetFolder(stagingDir))
                {
                    DeleteAssetIfExists(stagingDir);
                    return ASMLiteGeneratedAssetMirrorResult.Fail(
                        operation: ASMLiteGeneratedAssetMirrorOperation.StageVendorizedMirror,
                        failedStage: ASMLiteGeneratedAssetMirrorStage.Verify,
                        sourcePath: sourcePrefix,
                        targetPath: targetDir,
                        stagingPath: stagingDir,
                        backupPath: string.Empty,
                        assetCount: copiedAssetCount,
                        message: "[ASM-Lite] Vendorized mirror staging verification failed before the staged folder was promoted.",
                        contextPath: stagingDir,
                        remediation: "Ensure the staged generated assets load before vendorized promotion.");
                }

                if (ShouldFailForTesting(ASMLiteGeneratedAssetMirrorTestFailurePoint.AfterStagedCopy))
                {
                    DeleteAssetIfExists(stagingDir);
                    return ASMLiteGeneratedAssetMirrorResult.Fail(
                        operation: ASMLiteGeneratedAssetMirrorOperation.StageVendorizedMirror,
                        failedStage: ASMLiteGeneratedAssetMirrorStage.Execute,
                        sourcePath: sourcePrefix,
                        targetPath: targetDir,
                        stagingPath: stagingDir,
                        backupPath: string.Empty,
                        assetCount: copiedAssetCount,
                        message: "[ASM-Lite] Injected staged-copy failure before vendorized mirror promotion.",
                        contextPath: stagingDir,
                        remediation: "Disable the staged-copy failure injection after validating rollback behavior.");
                }

                if (AssetDatabase.IsValidFolder(targetDir))
                {
                    backupDir = CreateUniqueFolderName(avatarFolder, upgradingLegacy ? LegacyBackupPrefix : "GeneratedAssets__backup__");
                    string moveTargetError = AssetDatabase.MoveAsset(targetDir, backupDir);
                    AssetDatabase.Refresh();
                    if (!string.IsNullOrEmpty(moveTargetError))
                    {
                        DeleteAssetIfExists(stagingDir);
                        return ASMLiteGeneratedAssetMirrorResult.Fail(
                            operation: ASMLiteGeneratedAssetMirrorOperation.StageVendorizedMirror,
                            failedStage: ASMLiteGeneratedAssetMirrorStage.Execute,
                            sourcePath: sourcePrefix,
                            targetPath: targetDir,
                            stagingPath: stagingDir,
                            backupPath: backupDir,
                            assetCount: copiedAssetCount,
                            message: "[ASM-Lite] Vendorized mirror staging failed while moving the existing generated-assets folder into rollback backup.",
                            contextPath: targetDir,
                            remediation: moveTargetError);
                    }
                }

                promotionAttempted = true;
                string promoteError = AssetDatabase.MoveAsset(stagingDir, targetDir);
                AssetDatabase.Refresh();
                if (!string.IsNullOrEmpty(promoteError) || !VerifyGeneratedAssetFolder(targetDir))
                {
                    bool rollbackSucceeded = RestoreFolderFromBackup(targetDir, backupDir);
                    DeleteAssetIfExists(stagingDir);
                    return ASMLiteGeneratedAssetMirrorResult.Fail(
                        operation: ASMLiteGeneratedAssetMirrorOperation.StageVendorizedMirror,
                        failedStage: string.IsNullOrEmpty(promoteError)
                            ? ASMLiteGeneratedAssetMirrorStage.Verify
                            : ASMLiteGeneratedAssetMirrorStage.Execute,
                        sourcePath: sourcePrefix,
                        targetPath: targetDir,
                        stagingPath: stagingDir,
                        backupPath: backupDir,
                        assetCount: copiedAssetCount,
                        message: string.IsNullOrEmpty(promoteError)
                            ? "[ASM-Lite] Vendorized mirror verification failed after promoting the staged folder."
                            : "[ASM-Lite] Vendorized mirror promotion failed while replacing the active generated-assets folder.",
                        contextPath: string.IsNullOrEmpty(promoteError) ? targetDir : stagingDir,
                        remediation: string.IsNullOrEmpty(promoteError)
                            ? "Ensure the promoted generated assets load before continuing vendorization."
                            : promoteError,
                        rollbackAttempted: true,
                        rollbackSucceeded: rollbackSucceeded);
                }

                return ASMLiteGeneratedAssetMirrorResult.Pass(
                    operation: ASMLiteGeneratedAssetMirrorOperation.StageVendorizedMirror,
                    sourcePath: sourcePrefix,
                    targetPath: targetDir,
                    stagingPath: string.Empty,
                    backupPath: backupDir,
                    assetCount: copiedAssetCount,
                    message: $"[ASM-Lite] Staged {copiedAssetCount} generated assets into '{targetDir}' for attached vendorization.",
                    owner: avatar);
            }
            catch (Exception ex)
            {
                // A copy failure has not replaced the old target and has no backup to restore.
                bool rollbackAttempted = promotionAttempted || !string.IsNullOrEmpty(backupDir);
                bool rollbackSucceeded = !rollbackAttempted || RestoreFolderFromBackup(targetDir, backupDir);
                DeleteAssetIfExists(stagingDir);
                return ASMLiteGeneratedAssetMirrorResult.Fail(
                    operation: ASMLiteGeneratedAssetMirrorOperation.StageVendorizedMirror,
                    failedStage: ASMLiteGeneratedAssetMirrorStage.Execute,
                    sourcePath: sourcePrefix,
                    targetPath: targetDir,
                    stagingPath: stagingDir,
                    backupPath: backupDir,
                    assetCount: copiedAssetCount,
                    message: "[ASM-Lite] Vendorized mirror staging threw an exception.",
                    contextPath: ex.GetType().Name,
                    remediation: ex.Message,
                    rollbackAttempted: rollbackAttempted,
                    rollbackSucceeded: rollbackSucceeded);
            }
        }

        internal static ASMLiteGeneratedAssetMirrorResult RollbackVendorizedMirror(ASMLiteGeneratedAssetMirrorResult mirrorResult)
        {
            if (mirrorResult == null)
            {
                return ASMLiteGeneratedAssetMirrorResult.Fail(
                    operation: ASMLiteGeneratedAssetMirrorOperation.RollbackVendorizedMirror,
                    failedStage: ASMLiteGeneratedAssetMirrorStage.Preflight,
                    sourcePath: string.Empty,
                    targetPath: string.Empty,
                    stagingPath: string.Empty,
                    backupPath: string.Empty,
                    assetCount: 0,
                    message: "[ASM-Lite] Vendorized mirror rollback failed because the prior mirror result was null.",
                    contextPath: "mirrorResult",
                    remediation: "Pass the successful mirror-stage result into rollback.");
            }

            bool rollbackSucceeded;
            try
            {
                rollbackSucceeded = !ShouldFailForTesting(ASMLiteGeneratedAssetMirrorTestFailurePoint.DuringMirrorRollback)
                    && RestoreFolderFromBackup(mirrorResult.TargetPath, mirrorResult.BackupPath);
            }
            catch (Exception ex)
            {
                return ASMLiteGeneratedAssetMirrorResult.Fail(
                    ASMLiteGeneratedAssetMirrorOperation.RollbackVendorizedMirror,
                    ASMLiteGeneratedAssetMirrorStage.Rollback,
                    mirrorResult.SourcePath, mirrorResult.TargetPath, mirrorResult.StagingPath,
                    mirrorResult.BackupPath, mirrorResult.AssetCount,
                    "[ASM-Lite] Vendorized mirror rollback failed: " + ex.Message,
                    mirrorResult.TargetPath, "Restore the retained recovery backup manually.", true, false);
            }
            return rollbackSucceeded
                ? ASMLiteGeneratedAssetMirrorResult.Pass(
                    operation: ASMLiteGeneratedAssetMirrorOperation.RollbackVendorizedMirror,
                    sourcePath: mirrorResult.SourcePath,
                    targetPath: mirrorResult.TargetPath,
                    stagingPath: mirrorResult.StagingPath,
                    backupPath: mirrorResult.BackupPath,
                    assetCount: mirrorResult.AssetCount,
                    message: $"[ASM-Lite] Restored vendorized mirror folder state for '{mirrorResult.TargetPath}'.")
                : ASMLiteGeneratedAssetMirrorResult.Fail(
                    operation: ASMLiteGeneratedAssetMirrorOperation.RollbackVendorizedMirror,
                    failedStage: ASMLiteGeneratedAssetMirrorStage.Rollback,
                    sourcePath: mirrorResult.SourcePath,
                    targetPath: mirrorResult.TargetPath,
                    stagingPath: mirrorResult.StagingPath,
                    backupPath: mirrorResult.BackupPath,
                    assetCount: mirrorResult.AssetCount,
                    message: "[ASM-Lite] Vendorized mirror rollback failed while restoring the prior folder state.",
                    contextPath: mirrorResult.TargetPath,
                    remediation: "Manually restore the generated-assets folder from the rollback backup.",
                    rollbackAttempted: true,
                    rollbackSucceeded: false);
        }

        internal static void ThrowBeforeFinalizeForTesting(string targetPath)
        {
            if (ShouldFailForTesting(ASMLiteGeneratedAssetMirrorTestFailurePoint.BeforeFinalize)
                && targetPath?.EndsWith("/GeneratedAssets", StringComparison.Ordinal) == true)
                throw new InvalidOperationException("Injected failure before mirror finalization.");
        }

        internal static ASMLiteGeneratedAssetMirrorResult FinalizeVendorizedMirror(ASMLiteGeneratedAssetMirrorResult mirrorResult) =>
            FinalizeVendorizedMirror(mirrorResult?.Owner, mirrorResult);

        private static ASMLiteGeneratedAssetMirrorResult FinalizeVendorizedMirror(
            VRCAvatarDescriptor avatar, ASMLiteGeneratedAssetMirrorResult mirrorResult)
        {
            ThrowBeforeFinalizeForTesting(mirrorResult?.TargetPath);

            if (mirrorResult == null || string.IsNullOrWhiteSpace(mirrorResult.BackupPath))
            {
                return ASMLiteGeneratedAssetMirrorResult.Pass(
                    operation: ASMLiteGeneratedAssetMirrorOperation.FinalizeVendorizedMirror,
                    sourcePath: mirrorResult?.SourcePath,
                    targetPath: mirrorResult?.TargetPath,
                    stagingPath: mirrorResult?.StagingPath,
                    backupPath: mirrorResult?.BackupPath,
                    assetCount: mirrorResult?.AssetCount ?? 0,
                    message: "[ASM-Lite] Vendorized mirror finalization had no backup folder to clean up.");
            }

            var inspection = ASMLiteLifecycleVerification.InspectGeneratedAssetBackups(avatar, forDeletion: true, mirrorResult)[0];
            var retained = CheckBackupBeforeDeletion(mirrorResult, ASMLiteGeneratedAssetMirrorOperation.FinalizeVendorizedMirror, inspection);
            if (retained != null)
            {
                LogRetainedBackup(retained);
                return retained;
            }

            bool deleted = AssetDatabase.DeleteAsset(mirrorResult.BackupPath);
            AssetDatabase.Refresh();
            return CompleteVendorizedMirrorFinalization(mirrorResult, deleted);
        }

        internal static (ASMLiteGeneratedAssetMirrorResult First, ASMLiteGeneratedAssetMirrorResult Second) FinalizeVendorizedMirrors(
            VRCAvatarDescriptor avatar, ASMLiteGeneratedAssetMirrorResult first, ASMLiteGeneratedAssetMirrorResult second)
        {
            const ASMLiteGeneratedAssetMirrorOperation operation = ASMLiteGeneratedAssetMirrorOperation.FinalizeVendorizedMirror;
            if (string.IsNullOrWhiteSpace(first?.BackupPath) || string.IsNullOrWhiteSpace(second?.BackupPath))
                return (FinalizeSingle(first), FinalizeSingle(second));

            var inspections = ASMLiteLifecycleVerification.InspectGeneratedAssetBackups(avatar, forDeletion: true, first, second);
            var firstRetained = Prepare(first, inspections[0]);
            var secondRetained = Prepare(second, inspections[1]);

            // A refusal or exception for one backup must not suppress independent cleanup.
            ASMLiteGeneratedAssetMirrorResult FinalizeSingle(ASMLiteGeneratedAssetMirrorResult graph)
            {
                try { return FinalizeVendorizedMirror(avatar, graph); }
                catch (Exception ex) { return Failure(graph, ex); }
            }

            ASMLiteGeneratedAssetMirrorResult Prepare(ASMLiteGeneratedAssetMirrorResult graph,
                ASMLiteGeneratedAssetBackupRetirement.Inspection inspection)
            {
                try
                {
                    ThrowBeforeFinalizeForTesting(graph.TargetPath);
                    return CheckBackupBeforeDeletion(graph, operation, inspection);
                }
                catch (Exception ex) { return Failure(graph, ex); }
            }

            ASMLiteGeneratedAssetMirrorResult Failure(ASMLiteGeneratedAssetMirrorResult graph, Exception ex) =>
                ASMLiteGeneratedAssetMirrorResult.Fail(operation, ASMLiteGeneratedAssetMirrorStage.Execute,
                    graph?.SourcePath, graph?.TargetPath, graph?.StagingPath, graph?.BackupPath, graph?.AssetCount ?? 0,
                    ex.Message, graph?.BackupPath, "Review the retained backup before retrying cleanup.");
            bool firstDeleted = false;
            bool secondDeleted = false;
            if (firstRetained == null && secondRetained == null)
            {
                // Only independent backups reach a single delete call. A partial failure
                // cannot strand a surviving backup with a broken edge to the other.
                var failed = new List<string>();
                AssetDatabase.DeleteAssets(new[] { first.BackupPath, second.BackupPath }, failed);
                firstDeleted = !failed.Contains(first.BackupPath);
                secondDeleted = !failed.Contains(second.BackupPath);
            }
            else if (firstRetained == null)
            {
                firstDeleted = AssetDatabase.DeleteAsset(first.BackupPath);
            }
            else if (secondRetained == null)
            {
                secondDeleted = AssetDatabase.DeleteAsset(second.BackupPath);
            }

            if (firstRetained == null || secondRetained == null)
                AssetDatabase.Refresh();
            var firstResult = firstRetained ?? CompleteVendorizedMirrorFinalization(first, firstDeleted);
            var secondResult = secondRetained ?? CompleteVendorizedMirrorFinalization(second, secondDeleted);
            LogRetainedBackup(firstRetained);
            LogRetainedBackup(secondRetained);

            // A deleted consumer may have been the only blocker for its sibling. Retry
            // with a fresh scan after deletion and refresh; never reuse a safety decision.
            if (secondDeleted && inspections[0].SiblingConsumer == 1)
                firstResult = FinalizeVendorizedMirror(avatar, first);
            if (firstDeleted && inspections[1].SiblingConsumer == 0)
                secondResult = FinalizeVendorizedMirror(avatar, second);
            return (firstResult, secondResult);
        }

        private static ASMLiteGeneratedAssetMirrorResult CompleteVendorizedMirrorFinalization(
            ASMLiteGeneratedAssetMirrorResult mirrorResult, bool deleted)
        {
            if (!deleted)
            {
                return ASMLiteGeneratedAssetMirrorResult.Fail(
                    operation: ASMLiteGeneratedAssetMirrorOperation.FinalizeVendorizedMirror,
                    failedStage: ASMLiteGeneratedAssetMirrorStage.Execute,
                    sourcePath: mirrorResult.SourcePath,
                    targetPath: mirrorResult.TargetPath,
                    stagingPath: mirrorResult.StagingPath,
                    backupPath: mirrorResult.BackupPath,
                    assetCount: mirrorResult.AssetCount,
                    message: "[ASM-Lite] Vendorized mirror finalization failed while deleting the rollback backup folder.",
                    contextPath: mirrorResult.BackupPath,
                    remediation: "Delete the stale rollback backup folder after verifying the promoted generated assets are correct.");
            }

            DeleteAssetFolderIfEmpty(Path.GetDirectoryName(mirrorResult.BackupPath)?.Replace('\\', '/'));
            DeleteAssetFolderIfEmpty(Path.GetDirectoryName(Path.GetDirectoryName(mirrorResult.BackupPath) ?? string.Empty)?.Replace('\\', '/'));
            return ASMLiteGeneratedAssetMirrorResult.Pass(
                operation: ASMLiteGeneratedAssetMirrorOperation.FinalizeVendorizedMirror,
                sourcePath: mirrorResult.SourcePath,
                targetPath: mirrorResult.TargetPath,
                stagingPath: mirrorResult.StagingPath,
                backupPath: mirrorResult.BackupPath,
                assetCount: mirrorResult.AssetCount,
                message: $"[ASM-Lite] Removed rollback backup folder '{mirrorResult.BackupPath}' after successful vendorization.");
        }

        internal static ASMLiteGeneratedAssetMirrorResult RetargetAvatarGeneratedAssetsToVendorized(VRCAvatarDescriptor avatar, string vendorizedDir)
        {
            var packageRetarget = RetargetAvatarGeneratedAssets(
                avatar,
                NormalizeAssetPath(ASMLiteAssetPaths.GeneratedDir),
                NormalizeAssetPath(vendorizedDir),
                ASMLiteGeneratedAssetMirrorOperation.RetargetAvatarToVendorized,
                "[ASM-Lite] Failed to retarget avatar generated-asset references to the vendorized mirror folder.");
            if (!packageRetarget.Success || avatar == null) return packageRetarget;
            return RetargetAvatarGeneratedAssets(avatar, ResolveAvatarWorkingDirectory(avatar), NormalizeAssetPath(vendorizedDir),
                ASMLiteGeneratedAssetMirrorOperation.RetargetAvatarToVendorized,
                "[ASM-Lite] Failed to retarget the avatar-owned working references to the selected generated graph.");
        }

        internal static ASMLiteGeneratedAssetMirrorResult RestoreAvatarGeneratedAssetsToPackageManaged(VRCAvatarDescriptor avatar, string vendorizedDir)
        {
            return RetargetAvatarGeneratedAssets(
                avatar,
                NormalizeAssetPath(vendorizedDir),
                NormalizeAssetPath(ASMLiteAssetPaths.GeneratedDir),
                ASMLiteGeneratedAssetMirrorOperation.RestoreAvatarToPackageManaged,
                "[ASM-Lite] Failed to restore avatar generated-asset references back to package-managed assets.");
        }

        internal static ASMLiteGeneratedAssetMirrorResult ValidateVendorizedFolderForDelete(
            VRCAvatarDescriptor avatar, string vendorizedDir, string payloadDir = null)
        {
            string normalizedDir = NormalizeAssetPath(vendorizedDir);
            string expectedDir = ASMLiteGeneratedOwnershipPolicy.VendorizedGeneratedAssetsRoot + "/"
                + BuildVendorizeAvatarFolderKey(avatar) + "/GeneratedAssets";
            string payloadPath = payloadDir ?? normalizedDir;
            bool owned = avatar != null
                && ASMLiteGeneratedOwnershipPolicy.ClassifyAssetPath(normalizedDir) == ASMLiteGeneratedReferenceKind.Vendorized
                && string.Equals(normalizedDir, expectedDir, StringComparison.Ordinal)
                && (payloadDir == null || (Path.GetDirectoryName(payloadPath) == Path.GetDirectoryName(normalizedDir)
                    && System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(payloadPath), @"^GeneratedAssets__delete__[0-9a-f]{8}$")))
                && ((!Directory.Exists(ResolveProjectPhysicalAssetPath(payloadPath)) && !File.Exists(ResolveProjectPhysicalAssetPath(payloadPath)))
                    || IsOwnedVendorizedPayload(payloadPath));
            return owned
                ? ASMLiteGeneratedAssetMirrorResult.Pass(
                    ASMLiteGeneratedAssetMirrorOperation.BackupVendorizedFolderForDelete,
                    normalizedDir, normalizedDir, string.Empty, string.Empty, 0,
                    "[ASM-Lite] Vendorized folder ownership verified.")
                : ASMLiteGeneratedAssetMirrorResult.Fail(
                    ASMLiteGeneratedAssetMirrorOperation.BackupVendorizedFolderForDelete,
                    ASMLiteGeneratedAssetMirrorStage.Preflight,
                    normalizedDir, normalizedDir, string.Empty, string.Empty, 0,
                    "[ASM-Lite] Refusing to delete a folder without matching avatar and generated-payload ownership.",
                    normalizedDir, "Restore the avatar's own generated-assets path. Preserve unrelated assets outside its generated payload.");
        }

        internal static bool IsOwnedWorkingFolder(VRCAvatarDescriptor avatar, string folder)
        {
            return avatar != null && string.Equals(NormalizeAssetPath(folder), ResolveAvatarWorkingDirectory(avatar), StringComparison.Ordinal)
                && AssetDatabase.IsValidFolder(folder) && IsOwnedVendorizedPayload(folder);
        }

        private static bool IsOwnedVendorizedPayload(string folder, bool legacyLayout = false)
        {
            if (!VerifyGeneratedAssetFolder(folder))
                return false;
            var parameters = AssetDatabase.LoadAssetAtPath<VRCExpressionParameters>(folder + "/" + Path.GetFileName(ASMLiteAssetPaths.ExprParams));
            var controller = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>(folder + "/" + Path.GetFileName(ASMLiteAssetPaths.FXController));
            if (parameters?.parameters == null || !parameters.parameters.All(ASMLiteGeneratedOwnershipPolicy.IsGeneratedExpressionParameter)
                || !parameters.parameters.Any(p => p.name == ASMLiteBuilder.CtrlParam && p.valueType == VRCExpressionParameters.ValueType.Int && !p.networkSynced)
                || controller == null || !controller.layers.Any(ASMLiteGeneratedOwnershipPolicy.IsGeneratedFxLayer)
                || !controller.layers.All(ASMLiteGeneratedOwnershipPolicy.IsGeneratedFxLayer)
                || !controller.parameters.Any(p => p.name == ASMLiteBuilder.CtrlParam && p.type == AnimatorControllerParameterType.Int))
                return false;

            string fullPath = ResolveProjectPhysicalAssetPath(folder);
            string avatarFolder = Path.GetDirectoryName(fullPath);
            string vendorRoot = Path.GetDirectoryName(avatarFolder);
            if ((File.GetAttributes(fullPath) & FileAttributes.ReparsePoint) != 0
                || (File.GetAttributes(avatarFolder) & FileAttributes.ReparsePoint) != 0
                || (File.GetAttributes(vendorRoot) & FileAttributes.ReparsePoint) != 0
                || Directory.GetDirectories(fullPath).Length != 0)
                return false;
            int menuCount = 0;
            foreach (string file in Directory.GetFiles(fullPath))
            {
                string name = Path.GetFileName(file);
                bool meta = name.EndsWith(".meta", StringComparison.Ordinal);
                if (meta)
                {
                    name = name.Substring(0, name.Length - ".meta".Length);
                    if (!File.Exists(Path.Combine(fullPath, name))) return false;
                }
                bool ownedName = name == Path.GetFileName(ASMLiteAssetPaths.FXController)
                    || name == Path.GetFileName(ASMLiteAssetPaths.ExprParams)
                    || name == Path.GetFileName(ASMLiteAssetPaths.Menu)
                    || name == ASMLiteGeneratedOwnershipPolicy.PresetsMenuFileName
                    || System.Text.RegularExpressions.Regex.IsMatch(name, @"^ASMLite_Slot[1-8]_(Menu|ConfirmMenu|ResetConfirmMenu)\.asset$");
                if (!ownedName || (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                    return false;
                if (!meta && ASMLiteGeneratedOwnershipPolicy.IsGeneratedMenuAssetPath(name))
                {
                    var menu = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(folder + "/" + name);
                    if (legacyLayout)
                    {
                        if (!MatchesLegacyMenu(name, menu)) return false;
                        menuCount++;
                        continue;
                    }
                    if (menu?.controls == null || !menu.controls.All(control => control != null
                        && ((control.type == VRCExpressionsMenu.Control.ControlType.SubMenu && control.subMenu != null
                            && ASMLiteGeneratedOwnershipPolicy.PathStartsWith(AssetDatabase.GetAssetPath(control.subMenu), folder))
                            || (control.type == VRCExpressionsMenu.Control.ControlType.Button && control.parameter?.name == ASMLiteBuilder.CtrlParam))))
                        return false;
                }
            }
            return !legacyLayout || menuCount == 2 + 8 * 3;
        }

        private static bool MatchesLegacyMenu(string file, VRCExpressionsMenu menu)
        {
            if (menu?.controls == null) return false;
            var controls = menu.controls;
            bool Links(int i, string target)
            {
                var control = controls[i];
                return control != null && control.type == VRCExpressionsMenu.Control.ControlType.SubMenu
                    && control.subMenu != null && AssetDatabase.GetAssetPath(control.subMenu) == ASMLiteAssetPaths.GeneratedDir + "/" + target;
            }
            bool Button(int i, int value)
            {
                var control = controls[i];
                return control != null && control.type == VRCExpressionsMenu.Control.ControlType.Button
                    && control.parameter?.name == ASMLiteBuilder.CtrlParam && control.value == value && control.subMenu == null;
            }

            if (file == Path.GetFileName(ASMLiteAssetPaths.Menu))
                return controls.Count == 1 && Links(0, ASMLiteGeneratedOwnershipPolicy.PresetsMenuFileName);
            if (file == ASMLiteGeneratedOwnershipPolicy.PresetsMenuFileName)
            {
                if (controls.Count < 1 || controls.Count > 8) return false;
                for (int i = 0; i < controls.Count; i++)
                    if (!Links(i, $"ASMLite_Slot{i + 1}_Menu.asset")) return false;
                return true;
            }

            // The file allowlist above has already restricted this to a single slot digit.
            int slot = file["ASMLite_Slot".Length] - '0';
            string prefix = $"ASMLite_Slot{slot}_";
            if (file == prefix + "Menu.asset")
                return controls.Count == 3 && Links(0, prefix + "ConfirmMenu.asset")
                    && Button(1, slot * 3 - 1) && Links(2, prefix + "ResetConfirmMenu.asset");
            return controls.Count == 1 && Button(0, file == prefix + "ConfirmMenu.asset" ? slot * 3 - 2 : slot * 3);
        }

        internal static ASMLiteGeneratedAssetMirrorResult BackupVendorizedFolderForDelete(VRCAvatarDescriptor avatar, string vendorizedDir)
        {
            string normalizedDir = NormalizeAssetPath(vendorizedDir);
            var ownership = ValidateVendorizedFolderForDelete(avatar, normalizedDir);
            if (!ownership.Success)
                return ownership;
            if (string.IsNullOrWhiteSpace(normalizedDir) || !AssetDatabase.IsValidFolder(normalizedDir))
            {
                return ASMLiteGeneratedAssetMirrorResult.Pass(
                    operation: ASMLiteGeneratedAssetMirrorOperation.BackupVendorizedFolderForDelete,
                    sourcePath: normalizedDir,
                    targetPath: normalizedDir,
                    stagingPath: string.Empty,
                    backupPath: string.Empty,
                    assetCount: 0,
                    message: "[ASM-Lite] No vendorized generated-assets folder existed to back up for deletion.");
            }

            if (ShouldFailForTesting(ASMLiteGeneratedAssetMirrorTestFailurePoint.DuringVendorizedFolderDelete))
            {
                return ASMLiteGeneratedAssetMirrorResult.Fail(
                    operation: ASMLiteGeneratedAssetMirrorOperation.BackupVendorizedFolderForDelete,
                    failedStage: ASMLiteGeneratedAssetMirrorStage.Execute,
                    sourcePath: normalizedDir,
                    targetPath: normalizedDir,
                    stagingPath: string.Empty,
                    backupPath: string.Empty,
                    assetCount: 0,
                    message: "[ASM-Lite] Injected vendorized-folder delete failure before the folder was backed up for deletion.",
                    contextPath: normalizedDir,
                    remediation: "Disable the delete failure injection after validating rollback behavior.");
            }

            string parentFolder = Path.GetDirectoryName(normalizedDir)?.Replace('\\', '/');
            string backupDir = CreateUniqueFolderName(parentFolder, Path.GetFileName(normalizedDir) + "__delete__");
            string moveError = AssetDatabase.MoveAsset(normalizedDir, backupDir);
            AssetDatabase.Refresh();
            if (!string.IsNullOrEmpty(moveError) || AssetDatabase.IsValidFolder(normalizedDir))
            {
                bool rollbackSucceeded = RestoreMovedFolder(normalizedDir, backupDir);
                return ASMLiteGeneratedAssetMirrorResult.Fail(
                    operation: ASMLiteGeneratedAssetMirrorOperation.BackupVendorizedFolderForDelete,
                    failedStage: string.IsNullOrEmpty(moveError)
                        ? ASMLiteGeneratedAssetMirrorStage.Verify
                        : ASMLiteGeneratedAssetMirrorStage.Execute,
                    sourcePath: normalizedDir,
                    targetPath: normalizedDir,
                    stagingPath: string.Empty,
                    backupPath: backupDir,
                    assetCount: 0,
                    message: string.IsNullOrEmpty(moveError)
                        ? "[ASM-Lite] Vendorized-folder delete staging failed because the source folder still existed after backup move."
                        : "[ASM-Lite] Vendorized-folder delete staging failed while moving the active folder into rollback backup.",
                    contextPath: normalizedDir,
                    remediation: string.IsNullOrEmpty(moveError)
                        ? "Ensure the vendorized folder can be removed before attached return commits."
                        : moveError,
                    rollbackAttempted: true,
                    rollbackSucceeded: rollbackSucceeded);
            }

            return ASMLiteGeneratedAssetMirrorResult.Pass(
                operation: ASMLiteGeneratedAssetMirrorOperation.BackupVendorizedFolderForDelete,
                sourcePath: normalizedDir,
                targetPath: normalizedDir,
                stagingPath: string.Empty,
                backupPath: backupDir,
                assetCount: 0,
                message: $"[ASM-Lite] Backed up vendorized generated-assets folder '{normalizedDir}' into '{backupDir}' before deletion commit.");
        }

        internal static ASMLiteGeneratedAssetMirrorResult RollbackVendorizedFolderDelete(ASMLiteGeneratedAssetMirrorResult deleteBackupResult)
        {
            if (deleteBackupResult == null)
            {
                return ASMLiteGeneratedAssetMirrorResult.Fail(
                    operation: ASMLiteGeneratedAssetMirrorOperation.RollbackVendorizedFolderDelete,
                    failedStage: ASMLiteGeneratedAssetMirrorStage.Preflight,
                    sourcePath: string.Empty,
                    targetPath: string.Empty,
                    stagingPath: string.Empty,
                    backupPath: string.Empty,
                    assetCount: 0,
                    message: "[ASM-Lite] Vendorized-folder delete rollback failed because the prior delete-backup result was null.",
                    contextPath: "deleteBackupResult",
                    remediation: "Pass the successful delete-backup result into rollback.");
            }

            bool rollbackSucceeded = RestoreMovedFolder(deleteBackupResult.TargetPath, deleteBackupResult.BackupPath);
            return rollbackSucceeded
                ? ASMLiteGeneratedAssetMirrorResult.Pass(
                    operation: ASMLiteGeneratedAssetMirrorOperation.RollbackVendorizedFolderDelete,
                    sourcePath: deleteBackupResult.SourcePath,
                    targetPath: deleteBackupResult.TargetPath,
                    stagingPath: deleteBackupResult.StagingPath,
                    backupPath: deleteBackupResult.BackupPath,
                    assetCount: deleteBackupResult.AssetCount,
                    message: $"[ASM-Lite] Restored vendorized generated-assets folder '{deleteBackupResult.TargetPath}' from rollback backup.")
                : ASMLiteGeneratedAssetMirrorResult.Fail(
                    operation: ASMLiteGeneratedAssetMirrorOperation.RollbackVendorizedFolderDelete,
                    failedStage: ASMLiteGeneratedAssetMirrorStage.Rollback,
                    sourcePath: deleteBackupResult.SourcePath,
                    targetPath: deleteBackupResult.TargetPath,
                    stagingPath: deleteBackupResult.StagingPath,
                    backupPath: deleteBackupResult.BackupPath,
                    assetCount: deleteBackupResult.AssetCount,
                    message: "[ASM-Lite] Vendorized-folder delete rollback failed while restoring the backed-up folder.",
                    contextPath: deleteBackupResult.TargetPath,
                    remediation: "Manually restore the vendorized folder from the rollback backup.",
                    rollbackAttempted: true,
                    rollbackSucceeded: false);
        }

        internal static ASMLiteGeneratedAssetMirrorResult FinalizeVendorizedFolderDelete(VRCAvatarDescriptor avatar, ASMLiteGeneratedAssetMirrorResult deleteBackupResult)
        {
            if (deleteBackupResult == null || !deleteBackupResult.Success
                || deleteBackupResult.Operation != ASMLiteGeneratedAssetMirrorOperation.BackupVendorizedFolderForDelete)
                return ValidateVendorizedFolderForDelete(avatar, string.Empty);
            var ownership = ValidateVendorizedFolderForDelete(avatar, deleteBackupResult.TargetPath,
                string.IsNullOrWhiteSpace(deleteBackupResult.BackupPath) ? null : deleteBackupResult.BackupPath);
            if (!ownership.Success)
                return ownership;
            if (string.IsNullOrWhiteSpace(deleteBackupResult.BackupPath))
            {
                return ASMLiteGeneratedAssetMirrorResult.Pass(
                    operation: ASMLiteGeneratedAssetMirrorOperation.FinalizeVendorizedFolderDelete,
                    sourcePath: deleteBackupResult?.SourcePath,
                    targetPath: deleteBackupResult?.TargetPath,
                    stagingPath: deleteBackupResult?.StagingPath,
                    backupPath: deleteBackupResult?.BackupPath,
                    assetCount: deleteBackupResult?.AssetCount ?? 0,
                    message: "[ASM-Lite] Vendorized-folder delete finalization had no rollback backup to remove.");
            }

            var inspection = ASMLiteLifecycleVerification.InspectGeneratedAssetBackups(avatar, forDeletion: true, deleteBackupResult)[0];
            var retained = CheckBackupBeforeDeletion(deleteBackupResult, ASMLiteGeneratedAssetMirrorOperation.FinalizeVendorizedFolderDelete, inspection);
            if (retained != null)
            {
                LogRetainedBackup(retained);
                return retained;
            }

            bool deleted = AssetDatabase.DeleteAsset(deleteBackupResult.BackupPath);
            AssetDatabase.Refresh();
            if (!deleted)
            {
                return ASMLiteGeneratedAssetMirrorResult.Fail(
                    operation: ASMLiteGeneratedAssetMirrorOperation.FinalizeVendorizedFolderDelete,
                    failedStage: ASMLiteGeneratedAssetMirrorStage.Execute,
                    sourcePath: deleteBackupResult.SourcePath,
                    targetPath: deleteBackupResult.TargetPath,
                    stagingPath: deleteBackupResult.StagingPath,
                    backupPath: deleteBackupResult.BackupPath,
                    assetCount: deleteBackupResult.AssetCount,
                    message: "[ASM-Lite] Vendorized-folder delete finalization failed while deleting the rollback backup folder.",
                    contextPath: deleteBackupResult.BackupPath,
                    remediation: "Delete the stale rollback backup folder after verifying the attached return completed cleanly.");
            }

            DeleteAssetFolderIfEmpty(Path.GetDirectoryName(deleteBackupResult.TargetPath)?.Replace('\\', '/'));
            DeleteAssetFolderIfEmpty(Path.GetDirectoryName(Path.GetDirectoryName(deleteBackupResult.TargetPath) ?? string.Empty)?.Replace('\\', '/'));
            return ASMLiteGeneratedAssetMirrorResult.Pass(
                operation: ASMLiteGeneratedAssetMirrorOperation.FinalizeVendorizedFolderDelete,
                sourcePath: deleteBackupResult.SourcePath,
                targetPath: deleteBackupResult.TargetPath,
                stagingPath: deleteBackupResult.StagingPath,
                backupPath: deleteBackupResult.BackupPath,
                assetCount: deleteBackupResult.AssetCount,
                message: $"[ASM-Lite] Deleted rollback backup folder '{deleteBackupResult.BackupPath}' after attached return completed.");
        }

        private static ASMLiteGeneratedAssetMirrorResult CheckBackupBeforeDeletion(
            ASMLiteGeneratedAssetMirrorResult graph,
            ASMLiteGeneratedAssetMirrorOperation operation,
            ASMLiteGeneratedAssetBackupRetirement.Inspection inspection)
        {
            if (inspection.FailureMessage != null)
                return ASMLiteGeneratedAssetMirrorResult.Fail(operation, ASMLiteGeneratedAssetMirrorStage.Verify,
                    graph.SourcePath, graph.TargetPath, graph.StagingPath, graph.BackupPath, graph.AssetCount,
                    inspection.FailureMessage, inspection.FailureContext, "Remove or retarget the reference before deleting the backup.");

            string retainedMessage;
            if (IsLegacyBackup(graph.BackupPath))
            {
                retainedMessage = $"[ASM-Lite] Rebuilt legacy menu links. Preserved the original assets at '{graph.BackupPath}'.";
            }
            else if (inspection.SavedOwnerAsset != null)
            {
                // Don't save scenes/prefabs implicitly or break their saved references
                // if the user discards the live changes.
                retainedMessage = $"[ASM-Lite] Retained backup '{graph.BackupPath}' because the saved asset '{inspection.SavedOwnerAsset}' still references it.";
            }
            else
            {
                return null;
            }
            return ASMLiteGeneratedAssetMirrorResult.Pass(operation, graph.SourcePath, graph.TargetPath,
                graph.StagingPath, graph.BackupPath, graph.AssetCount, retainedMessage);
        }

        private static bool IsLegacyBackup(string path) =>
            Path.GetFileName(path).StartsWith(LegacyBackupPrefix, StringComparison.Ordinal);

        private static void LogRetainedBackup(ASMLiteGeneratedAssetMirrorResult retained)
        {
            if (retained?.Success != true)
                return;
            if (IsLegacyBackup(retained.BackupPath))
                Debug.Log(retained.Message);
            else
                Debug.LogWarning(retained.Message);
        }

        internal static ASMLiteGeneratedAssetMirrorResult RetargetAvatarGeneratedAssets(
            VRCAvatarDescriptor avatar,
            string sourcePrefix,
            string destinationPrefix,
            ASMLiteGeneratedAssetMirrorOperation operation,
            string failureMessage)
        {
            if (avatar == null)
            {
                return ASMLiteGeneratedAssetMirrorResult.Fail(
                    operation: operation,
                    failedStage: ASMLiteGeneratedAssetMirrorStage.Preflight,
                    sourcePath: sourcePrefix,
                    targetPath: destinationPrefix,
                    stagingPath: string.Empty,
                    backupPath: string.Empty,
                    assetCount: 0,
                    message: failureMessage,
                    contextPath: "avatar",
                    remediation: "Pass a valid avatar descriptor before retargeting generated assets.");
            }

            if (string.IsNullOrWhiteSpace(destinationPrefix))
            {
                return ASMLiteGeneratedAssetMirrorResult.Fail(
                    operation: operation,
                    failedStage: ASMLiteGeneratedAssetMirrorStage.Preflight,
                    sourcePath: sourcePrefix,
                    targetPath: destinationPrefix,
                    stagingPath: string.Empty,
                    backupPath: string.Empty,
                    assetCount: 0,
                    message: failureMessage,
                    contextPath: "destinationPrefix",
                    remediation: "Pass a valid generated-assets destination path before retargeting avatar references.");
            }

            if (string.Equals(NormalizeAssetPath(sourcePrefix), NormalizeAssetPath(destinationPrefix), StringComparison.Ordinal))
                return ASMLiteGeneratedAssetMirrorResult.Pass(operation, sourcePrefix, destinationPrefix,
                    string.Empty, string.Empty, 0, "[ASM-Lite] Generated graph references already select the destination.");

            if (avatar.expressionParameters != null)
            {
                string exprPath = NormalizeAssetPath(AssetDatabase.GetAssetPath(avatar.expressionParameters));
                if (ASMLiteGeneratedOwnershipPolicy.PathStartsWith(exprPath, sourcePrefix))
                {
                    var replacement = AssetDatabase.LoadAssetAtPath<VRCExpressionParameters>(destinationPrefix + "/" + Path.GetFileName(exprPath));
                    if (replacement == null)
                    {
                        return ASMLiteGeneratedAssetMirrorResult.Fail(
                            operation: operation,
                            failedStage: ASMLiteGeneratedAssetMirrorStage.Execute,
                            sourcePath: sourcePrefix,
                            targetPath: destinationPrefix,
                            stagingPath: string.Empty,
                            backupPath: string.Empty,
                            assetCount: 0,
                            message: failureMessage,
                            contextPath: destinationPrefix + "/" + Path.GetFileName(exprPath),
                            remediation: "Ensure the target expression-parameters asset exists before retargeting avatar references.");
                    }

                    avatar.expressionParameters = replacement;
                    EditorUtility.SetDirty(avatar);
                }
            }

            if (avatar.expressionsMenu != null)
            {
                string menuPath = NormalizeAssetPath(AssetDatabase.GetAssetPath(avatar.expressionsMenu));
                if (ASMLiteGeneratedOwnershipPolicy.PathStartsWith(menuPath, sourcePrefix))
                {
                    var replacement = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(destinationPrefix + "/" + Path.GetFileName(menuPath));
                    if (replacement == null)
                    {
                        return ASMLiteGeneratedAssetMirrorResult.Fail(
                            operation: operation,
                            failedStage: ASMLiteGeneratedAssetMirrorStage.Execute,
                            sourcePath: sourcePrefix,
                            targetPath: destinationPrefix,
                            stagingPath: string.Empty,
                            backupPath: string.Empty,
                            assetCount: 0,
                            message: failureMessage,
                            contextPath: destinationPrefix + "/" + Path.GetFileName(menuPath),
                            remediation: "Ensure the target expressions-menu asset exists before retargeting avatar references.");
                    }

                    avatar.expressionsMenu = replacement;
                    EditorUtility.SetDirty(avatar);
                }

                RetargetMenuGeneratedSubmenus(avatar.expressionsMenu, sourcePrefix, destinationPrefix, new HashSet<VRCExpressionsMenu>());
            }

            for (int i = 0; i < avatar.baseAnimationLayers.Length; i++)
            {
                var layer = avatar.baseAnimationLayers[i];
                var controller = layer.animatorController;
                string controllerPath = NormalizeAssetPath(controller ? AssetDatabase.GetAssetPath(controller) : string.Empty);
                if (!ASMLiteGeneratedOwnershipPolicy.PathStartsWith(controllerPath, sourcePrefix))
                    continue;

                var replacement = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(destinationPrefix + "/" + Path.GetFileName(controllerPath));
                if (replacement == null)
                {
                    return ASMLiteGeneratedAssetMirrorResult.Fail(
                        operation: operation,
                        failedStage: ASMLiteGeneratedAssetMirrorStage.Execute,
                        sourcePath: sourcePrefix,
                        targetPath: destinationPrefix,
                        stagingPath: string.Empty,
                        backupPath: string.Empty,
                        assetCount: 0,
                        message: failureMessage,
                        contextPath: destinationPrefix + "/" + Path.GetFileName(controllerPath),
                        remediation: "Ensure the target FX controller exists before retargeting avatar references.");
                }

                layer.animatorController = replacement;
                avatar.baseAnimationLayers[i] = layer;
                EditorUtility.SetDirty(avatar);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            if (ASMLiteGeneratedOwnershipPolicy.HasDescriptorGeneratedReferencesUnderPrefix(avatar, sourcePrefix))
            {
                return ASMLiteGeneratedAssetMirrorResult.Fail(
                    operation: operation,
                    failedStage: ASMLiteGeneratedAssetMirrorStage.Verify,
                    sourcePath: sourcePrefix,
                    targetPath: destinationPrefix,
                    stagingPath: string.Empty,
                    backupPath: string.Empty,
                    assetCount: 0,
                    message: failureMessage,
                    contextPath: sourcePrefix,
                    remediation: "Verify all descriptor-level generated-asset references moved to the requested target prefix.");
            }

            return ASMLiteGeneratedAssetMirrorResult.Pass(
                operation: operation,
                sourcePath: sourcePrefix,
                targetPath: destinationPrefix,
                stagingPath: string.Empty,
                backupPath: string.Empty,
                assetCount: 0,
                message: $"[ASM-Lite] Retargeted avatar generated-asset references from '{sourcePrefix}' to '{destinationPrefix}'.");
        }

        private static int CopyGeneratedAssetsToFolder(string sourcePrefix, string stagingDir)
        {
            var generatedGuids = AssetDatabase.FindAssets(string.Empty, new[] { sourcePrefix });
            int copiedAssetCount = 0;
            for (int i = 0; i < generatedGuids.Length; i++)
            {
                string sourcePath = NormalizeAssetPath(AssetDatabase.GUIDToAssetPath(generatedGuids[i]));
                if (string.IsNullOrWhiteSpace(sourcePath) || AssetDatabase.IsValidFolder(sourcePath))
                    continue;

                string destinationPath = stagingDir + "/" + Path.GetFileName(sourcePath);
                if (!CopyGeneratedAsset(sourcePath, destinationPath, out string copyFailureReason))
                    throw new InvalidOperationException($"Failed to stage generated asset '{sourcePath}' to '{destinationPath}'. {copyFailureReason}");

                copiedAssetCount++;
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return copiedAssetCount;
        }

        private static bool CopyGeneratedAsset(string sourcePath, string destinationPath, out string failureReason)
        {
            failureReason = string.Empty;
            if (AssetDatabase.CopyAsset(sourcePath, destinationPath))
                return true;

            var sourceAsset = AssetDatabase.LoadMainAssetAtPath(sourcePath);
            if (sourceAsset == null)
            {
                failureReason = $"CopyAsset returned false and source asset did not load. sourceGuid='{AssetDatabase.AssetPathToGUID(sourcePath)}'.";
                return false;
            }

            string destinationFolder = Path.GetDirectoryName(destinationPath)?.Replace('\\', '/');
            if (string.IsNullOrWhiteSpace(destinationFolder) || !AssetDatabase.IsValidFolder(destinationFolder))
            {
                failureReason = $"CopyAsset returned false and clone destination folder was not valid. destinationFolder='{destinationFolder}' destinationFolderValid={AssetDatabase.IsValidFolder(destinationFolder)} sourceType='{sourceAsset.GetType().FullName}'.";
                return false;
            }

            var clonedAsset = UnityEngine.Object.Instantiate(sourceAsset);
            if (clonedAsset == null)
            {
                failureReason = $"CopyAsset returned false and Object.Instantiate returned null. sourceType='{sourceAsset.GetType().FullName}'.";
                return false;
            }

            clonedAsset.name = sourceAsset.name;
            AssetDatabase.CreateAsset(clonedAsset, destinationPath);
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(destinationPath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            bool destinationLoads = AssetDatabase.LoadMainAssetAtPath(destinationPath) != null;
            if (!destinationLoads)
                failureReason = $"CopyAsset returned false and cloned asset did not load after CreateAsset. sourceType='{sourceAsset.GetType().FullName}' destinationGuid='{AssetDatabase.AssetPathToGUID(destinationPath)}'.";
            return destinationLoads;
        }

        private static bool VerifyGeneratedAssetFolder(string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath) || !AssetDatabase.IsValidFolder(folderPath))
                return false;

            return AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(folderPath + "/" + Path.GetFileName(ASMLiteAssetPaths.FXController)) != null
                && AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(folderPath + "/" + Path.GetFileName(ASMLiteAssetPaths.Menu)) != null
                && AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(folderPath + "/" + Path.GetFileName(ASMLiteAssetPaths.ExprParams)) != null;
        }

        private static bool RestoreFolderFromBackup(string targetDir, string backupDir)
        {
            if (!string.IsNullOrWhiteSpace(backupDir) && !AssetDatabase.IsValidFolder(backupDir))
                return false;

            if (!string.IsNullOrWhiteSpace(targetDir) && AssetDatabase.IsValidFolder(targetDir))
                AssetDatabase.DeleteAsset(targetDir);

            bool restored = RestoreMovedFolder(targetDir, backupDir);
            AssetDatabase.Refresh();
            return restored;
        }

        private static bool RestoreMovedFolder(string targetDir, string backupDir)
        {
            if (string.IsNullOrWhiteSpace(backupDir) || !AssetDatabase.IsValidFolder(backupDir))
                return !AssetDatabase.IsValidFolder(targetDir);

            if (AssetDatabase.IsValidFolder(targetDir))
                AssetDatabase.DeleteAsset(targetDir);

            string moveError = AssetDatabase.MoveAsset(backupDir, targetDir);
            AssetDatabase.Refresh();
            return string.IsNullOrEmpty(moveError) && AssetDatabase.IsValidFolder(targetDir);
        }

        private static void RetargetMenuGeneratedSubmenus(VRCExpressionsMenu menu, string sourcePrefix,
            string destinationPrefix, HashSet<VRCExpressionsMenu> visited, bool staging = false)
        {
            if (menu == null || !visited.Add(menu))
                return;

            // Live avatar menus can contain generated links. A staging pass must never edit those menus.
            if (staging && !ASMLiteGeneratedOwnershipPolicy.PathStartsWith(AssetDatabase.GetAssetPath(menu), destinationPrefix))
                throw new InvalidOperationException("Staged ASM-Lite menu tree contains a missing or external submenu.");
            if (menu.controls == null)
                return;

            for (int i = 0; i < menu.controls.Count; i++)
            {
                var control = menu.controls[i];
                if (control?.subMenu == null)
                    continue;

                string subPath = NormalizeAssetPath(AssetDatabase.GetAssetPath(control.subMenu));
                if (ASMLiteGeneratedOwnershipPolicy.PathStartsWith(subPath, sourcePrefix))
                {
                    string newPath = destinationPrefix + "/" + Path.GetFileName(subPath);
                    var replacement = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(newPath);
                    if (replacement != null)
                    {
                        control.subMenu = replacement;
                        menu.controls[i] = control;
                        EditorUtility.SetDirty(menu);
                    }
                }

                RetargetMenuGeneratedSubmenus(control.subMenu, sourcePrefix, destinationPrefix, visited, staging);
            }
        }


        private static string EnsureVendorizeAvatarFolder(VRCAvatarDescriptor avatar)
        {
            string root = EnsureAssetFolder("Assets", "ASM-Lite");
            return EnsureAssetFolder(root, BuildVendorizeAvatarFolderKey(avatar));
        }

        private static string BuildVendorizeAvatarFolderKey(VRCAvatarDescriptor avatar)
        {
            if (avatar == null) return "Avatar__avatar";
            string avatarKey = ResolveVendorizeAvatarFolderSuffix(avatar);
            string root = ASMLiteGeneratedOwnershipPolicy.VendorizedGeneratedAssetsRoot;
            string physicalRoot = ResolveProjectPhysicalAssetPath(root);
            if (Directory.Exists(physicalRoot))
            {
                if ((File.GetAttributes(physicalRoot) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Generated owner root must not be a reparse point.");
                // Display prefixes from older installs are decorative. The suffix must still
                // match this object, and callers separately verify the generated payload.
                // ponytail: scan immediate owners; add an index only if lookup becomes measurable.
                s_unsavedOwners.RemoveWhere(owner => owner == null);
                string instanceKey = avatar != null && s_unsavedOwners.Contains(avatar.gameObject)
                    ? unchecked((uint)avatar.gameObject.GetInstanceID()).ToString("x8") : avatarKey;
                var matches = Directory.GetDirectories(physicalRoot)
                    .Where(path => Path.GetFileName(path).EndsWith("__" + avatarKey, StringComparison.Ordinal)
                        || Path.GetFileName(path).EndsWith("__" + instanceKey, StringComparison.Ordinal))
                    .ToArray();
                if (matches.Length > 1)
                    throw new IOException("Multiple generated folders claim the same avatar identity; preserve them and resolve ownership before rebuilding.");
                if (matches.Length == 1)
                {
                    if ((File.GetAttributes(matches[0]) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("Generated owner folder must not be a reparse point.");
                    return Path.GetFileName(matches[0]);
                }
            }
            return "Avatar__" + avatarKey;
        }

        private static string ResolveVendorizeAvatarFolderSuffix(VRCAvatarDescriptor avatar)
        {
            GameObject avatarObject = avatar != null ? avatar.gameObject : null;
            if (avatarObject == null)
                return "avatar";

            if (CanUseStableAvatarFolderKey(avatarObject)
                && TryGetStableAvatarFolderKeyMaterial(avatarObject, out string stableKeyMaterial))
            {
                return ShortHashPathFragment(stableKeyMaterial);
            }

            s_unsavedOwners.Add(avatarObject);
            return unchecked((uint)avatarObject.GetInstanceID()).ToString("x8");
        }

        private static bool CanUseStableAvatarFolderKey(GameObject avatarObject)
        {
            if (avatarObject == null)
                return false;

            if (!string.IsNullOrWhiteSpace(avatarObject.scene.path))
                return true;

            return !string.IsNullOrWhiteSpace(AssetDatabase.GetAssetPath(avatarObject));
        }

        private static bool TryGetStableAvatarFolderKeyMaterial(GameObject avatarObject, out string stableKeyMaterial)
        {
            stableKeyMaterial = string.Empty;
            if (avatarObject == null)
                return false;

            try
            {
                var id = GlobalObjectId.GetGlobalObjectIdSlow(avatarObject);
                if (id.targetObjectId == 0 || GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) != avatarObject)
                    return false;

                stableKeyMaterial = id.ToString();
                return true;
            }
            catch
            {
                stableKeyMaterial = string.Empty;
                return false;
            }
        }

        private static string ShortHashPathFragment(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return "avatar";

            string hash = Hash128.Compute(value).ToString();
            if (string.IsNullOrWhiteSpace(hash))
                return "avatar";

            return hash.Length <= 12 ? hash : hash.Substring(0, 12);
        }

        private static string EnsureAssetFolder(string parent, string child)
        {
            string normalizedParent = NormalizeAssetPath(parent).TrimEnd('/');
            string candidate = normalizedParent + "/" + child;
            if (!AssetDatabase.IsValidFolder(candidate))
            {
                AssetDatabase.CreateFolder(normalizedParent, child);
                AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            }

            if (!AssetDatabase.IsValidFolder(candidate))
            {
                string physicalCandidate = ResolveProjectPhysicalAssetPath(candidate);
                Directory.CreateDirectory(physicalCandidate);
                EnsureFolderMetaFile(physicalCandidate);
                AssetDatabase.ImportAsset(candidate, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            }

            return candidate;
        }

        private static string CreateUniqueFolder(string parentFolder, string prefix)
        {
            string uniqueName = CreateUniqueFolderName(parentFolder, prefix);
            string uniqueParent = Path.GetDirectoryName(uniqueName)?.Replace('\\', '/');
            EnsureAssetFolder(uniqueParent, Path.GetFileName(uniqueName));
            return uniqueName;
        }

        private static string CreateUniqueFolderName(string parentFolder, string prefix)
        {
            string normalizedParent = NormalizeAssetPath(parentFolder).TrimEnd('/');
            string candidateName = prefix + Guid.NewGuid().ToString("N").Substring(0, 8);
            string candidate = normalizedParent + "/" + candidateName;
            while (AssetDatabase.IsValidFolder(candidate))
            {
                candidateName = prefix + Guid.NewGuid().ToString("N").Substring(0, 8);
                candidate = normalizedParent + "/" + candidateName;
            }

            return candidate;
        }

        private static void EnsureFolderMetaFile(string physicalFolderPath)
        {
            if (string.IsNullOrWhiteSpace(physicalFolderPath) || !Directory.Exists(physicalFolderPath))
                return;

            string trimmedPath = physicalFolderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string metaPath = trimmedPath + ".meta";
            if (File.Exists(metaPath))
                return;

            string metaContent =
                "fileFormatVersion: 2\n" +
                "guid: " + Guid.NewGuid().ToString("N") + "\n" +
                "folderAsset: yes\n" +
                "DefaultImporter:\n" +
                "  externalObjects: {}\n" +
                "  userData: \n" +
                "  assetBundleName: \n" +
                "  assetBundleVariant: \n";
            File.WriteAllText(metaPath, metaContent);
        }

        private static string ResolveProjectPhysicalAssetPath(string assetPath)
        {
            string projectRoot = Path.GetDirectoryName(Application.dataPath);
            return Path.GetFullPath(Path.Combine(projectRoot ?? string.Empty, NormalizeAssetPath(assetPath)));
        }

        private static void DeleteAssetIfExists(string assetPath)
        {
            if (string.IsNullOrWhiteSpace(assetPath))
                return;

            string normalized = NormalizeAssetPath(assetPath);
            if (AssetDatabase.IsValidFolder(normalized) || AssetDatabase.LoadMainAssetAtPath(normalized) != null)
            {
                AssetDatabase.DeleteAsset(normalized);
                AssetDatabase.Refresh();
            }
        }

        private static void DeleteAssetFolderIfEmpty(string assetFolderPath)
        {
            if (string.IsNullOrWhiteSpace(assetFolderPath))
                return;

            string normalizedPath = NormalizeAssetPath(assetFolderPath).TrimEnd('/');
            if (!AssetDatabase.IsValidFolder(normalizedPath))
                return;

            // AssetDatabase omits unimported files, hidden entries and orphan metadata.
            string physicalPath = ResolveProjectPhysicalAssetPath(normalizedPath);
            if ((File.GetAttributes(physicalPath) & FileAttributes.ReparsePoint) == 0
                && !Directory.EnumerateFileSystemEntries(physicalPath).Any())
                AssetDatabase.DeleteAsset(normalizedPath);
        }

        private static string NormalizeAssetPath(string path)
        {
            return ASMLiteGeneratedOwnershipPolicy.NormalizeAssetPath(path);
        }


        private static bool ShouldFailForTesting(ASMLiteGeneratedAssetMirrorTestFailurePoint failurePoint)
        {
            return (s_testFailurePoint & failurePoint) != 0;
        }

        private sealed class ScopedFailurePoint : IDisposable
        {
            private readonly Action _restore;
            private bool _disposed;

            internal ScopedFailurePoint(Action restore)
            {
                _restore = restore;
            }

            public void Dispose()
            {
                if (_disposed)
                    return;

                _disposed = true;
                _restore?.Invoke();
            }
        }
    }
}
