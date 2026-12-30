using System;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace ASMLite.Editor
{
    internal static partial class ASMLiteLifecycleTransactionService
    {
        internal static ASMLiteLifecycleTransactionResult ExecuteAttachedReturnToPackageManaged(ASMLiteComponent component, VRCAvatarDescriptor avatar)
        {
            var beforeState = ResolveToolState(avatar, component);
            if (component == null || avatar == null)
            {
                return ASMLiteLifecycleTransactionResult.Fail(
                    operation: ASMLiteLifecycleOperation.AttachedReturnToPackageManaged,
                    failedStage: ASMLiteLifecycleTransactionStage.Preflight,
                    beforeState: beforeState,
                    afterState: beforeState,
                    rollbackState: beforeState,
                    rollbackAttempted: false,
                    rollbackSucceeded: false,
                    contextPath: component == null ? "component" : "avatar",
                    remediation: "Pass a valid ASM-Lite component and avatar descriptor before restoring package-managed mode.",
                    message: "[ASM-Lite] Attached return transaction failed because component or avatar context was missing.");
            }

            if (beforeState != ASMLiteInstallationState.Vendorized)
            {
                return ASMLiteLifecycleTransactionResult.Fail(
                    operation: ASMLiteLifecycleOperation.AttachedReturnToPackageManaged,
                    failedStage: ASMLiteLifecycleTransactionStage.Preflight,
                    beforeState: beforeState,
                    afterState: beforeState,
                    rollbackState: beforeState,
                    rollbackAttempted: false,
                    rollbackSucceeded: false,
                    contextPath: "toolState",
                    remediation: "Run attached return only when ASM-Lite is attached in vendorized mode.",
                    message: $"[ASM-Lite] Attached return transaction expected Vendorized state but found {beforeState}.");
            }

            string vendorizedDir = NormalizeOptionalPath(component.vendorizedGeneratedAssetsPath);
            if (string.IsNullOrWhiteSpace(vendorizedDir))
            {
                return ASMLiteLifecycleTransactionResult.Fail(
                    operation: ASMLiteLifecycleOperation.AttachedReturnToPackageManaged,
                    failedStage: ASMLiteLifecycleTransactionStage.Preflight,
                    beforeState: beforeState,
                    afterState: beforeState,
                    rollbackState: beforeState,
                    rollbackAttempted: false,
                    rollbackSucceeded: false,
                    contextPath: "component.vendorizedGeneratedAssetsPath",
                    remediation: "Persist the vendorized generated-assets path before restoring package-managed mode.",
                    message: "[ASM-Lite] Attached return transaction failed because the component did not track a vendorized generated-assets path.");
            }

            var originalComponentState = CaptureComponentVendorizedState(component);
            using var routing = new ASMLiteBuilder.RoutingTransaction(component);
            ASMLiteGeneratedAssetMirrorResult deleteBackupResult = null;

            var ownership = ASMLiteGeneratedAssetMirrorService.ValidateVendorizedFolderForDelete(avatar, vendorizedDir);
            if (!ownership.Success)
            {
                return ASMLiteLifecycleTransactionResult.Fail(
                    ASMLiteLifecycleOperation.AttachedReturnToPackageManaged, ASMLiteLifecycleTransactionStage.Preflight,
                    beforeState, beforeState, beforeState, rollbackAttempted: false, rollbackSucceeded: false,
                    contextPath: ownership.ContextPath, remediation: ownership.Remediation, message: ownership.Message,
                    mirrorResult: ownership);
            }

            using var descriptor = ASMLiteDirectDeliveryRollbackSnapshot.Capture(avatar);
            var capture = ASMLiteFullControllerWiring.TryCaptureLiveFullControllerReferenceSnapshot(
                component, "Return to package managed", out var references);
            if (!capture.Success)
                return ASMLiteLifecycleTransactionResult.Fail(
                    ASMLiteLifecycleOperation.AttachedReturnToPackageManaged, ASMLiteLifecycleTransactionStage.Preflight,
                    beforeState, beforeState, beforeState, false, false, capture.ContextPath, capture.Remediation, capture.Message, capture);

            const ASMLiteLifecycleOperation operation = ASMLiteLifecycleOperation.AttachedReturnToPackageManaged;
            var stage = ASMLiteLifecycleTransactionStage.Execute;
            ASMLiteLifecycleTransactionResult Failure(string message, string context, string remediation,
                ASMLiteBuildDiagnosticResult diagnostic = null, ASMLiteGeneratedAssetMirrorResult mirror = null)
            {
                var observed = ResolveToolState(avatar, component);
                return ASMLiteLifecycleTransactionResult.Fail(operation, stage, beforeState, observed, observed,
                    false, false, context, remediation, message, diagnostic, mirror);
            }

            ASMLiteLifecycleTransactionResult Apply()
            {
                var refresh = ASMLiteFullControllerWiring.TryRefreshLiveFullControllerWiringWithDiagnostics(
                    component.gameObject, component, "Return To Package Managed Transaction Refresh");
                if (!refresh.Success)
                    return Failure(refresh.Message, refresh.ContextPath, refresh.Remediation, refresh);

                var retarget = ASMLiteGeneratedAssetMirrorService.RestoreAvatarGeneratedAssetsToPackageManaged(avatar, vendorizedDir);
                if (!retarget.Success)
                    return Failure(retarget.Message, retarget.ContextPath, retarget.Remediation, mirror: retarget);

                var live = ASMLiteFullControllerWiring.TryRetargetLiveFullControllerGeneratedAssetsWithDiagnostics(
                    component, ASMLiteAssetPaths.ResolveGeneratedDirectory(component), "Return To Package Managed Transaction Live Retarget");
                if (!live.Success)
                    return Failure(live.Message, live.ContextPath, live.Remediation, live);

                deleteBackupResult = ASMLiteGeneratedAssetMirrorService.BackupVendorizedFolderForDelete(avatar, vendorizedDir);
                if (!deleteBackupResult.Success)
                    return Failure(deleteBackupResult.Message, deleteBackupResult.ContextPath, deleteBackupResult.Remediation, mirror: deleteBackupResult);

                stage = ASMLiteLifecycleTransactionStage.Verify;
                ApplyComponentVendorizedState(component, false, string.Empty);
                if (!TryRefreshLiveInstallPathRouting(component, "Return To Package Managed Transaction Verify", routing, out string routingFailure))
                    return Failure(routingFailure, component.gameObject.name, "Rebuild install-path routing before completing attached return.");
                if (ShouldFailForTesting(ASMLiteLifecycleTransactionTestFailurePoint.DuringReturnVerify))
                    return Failure("[ASM-Lite] Injected attached-return verification failure after component state switched back to package-managed mode.",
                        vendorizedDir, "Disable the return verification failure injection after validating rollback behavior.");
                if (!ASMLiteLifecycleVerification.VerifyAttachedReturnState(component, avatar, vendorizedDir, out string message, out string context))
                    return Failure(message, context, "Re-run attached return after fixing the failing verification surface.");

                stage = ASMLiteLifecycleTransactionStage.Execute;
                var committed = ASMLiteLifecycleTransactionResult.Pass(operation, beforeState, ResolveToolState(avatar, component), -1,
                    $"[ASM-Lite] Attached return transaction restored package-managed generated assets for '{avatar.gameObject.name}'.",
                    mirrorResult: deleteBackupResult);
                var finalize = ASMLiteGeneratedAssetMirrorService.FinalizeVendorizedFolderDelete(avatar, deleteBackupResult);
                if (finalize.Success)
                    return committed;
                stage = MapMirrorStage(finalize.FailedStage);
                return Failure(finalize.Message, finalize.ContextPath, finalize.Remediation, mirror: finalize);
            }

            ASMLiteLifecycleTransactionResult result;
            try { result = Apply(); }
            catch (Exception ex) { result = Failure(ex.Message, ex.GetType().Name, "Inspect the retained backup before retrying."); }
            if (result.Success)
            {
                routing.Commit();
                return result;
            }

            // An inverse prefix substitution would rewrite pre-existing package links too.
            string error = null;
            try
            {
                if (deleteBackupResult?.Success == true)
                {
                    var restored = ASMLiteGeneratedAssetMirrorService.RollbackVendorizedFolderDelete(deleteBackupResult);
                    if (!restored.Success)
                        error = restored.ToLogString();
                }
                ApplyComponentVendorizedState(component, originalComponentState.UseVendorizedGeneratedAssets,
                    originalComponentState.VendorizedGeneratedAssetsPath);
                if (!descriptor.TryRestore(avatar, out string context, out string remediation))
                    error ??= context + ": " + remediation;
                var live = ASMLiteFullControllerWiring.TryRestoreLiveFullControllerReferenceSnapshot(
                    component, references, "Return To Package Managed Transaction Rollback");
                if (!live.Success)
                    error ??= live.ToLogString();
                if (!ASMLiteLifecycleVerification.VerifyAttachedStateAfterDetachRollback(component, avatar, beforeState,
                    vendorizedDir, descriptor.DetachedBaselineState, out string message, out context))
                    error ??= context + ": " + message;
            }
            catch (Exception ex) { error = ex.Message; }

            return ASMLiteLifecycleTransactionResult.Fail(operation, error == null ? result.FailedStage : ASMLiteLifecycleTransactionStage.Rollback,
                beforeState, result.AfterState, ResolveToolState(avatar, component), true, error == null,
                result.ContextPath, error ?? result.Remediation, result.Message, result.Diagnostic, result.MirrorResult ?? deleteBackupResult);
        }

        internal static ASMLiteLifecycleTransactionResult ExecuteDetachedReturnToPackageManagedRecovery(
            VRCAvatarDescriptor avatar,
            ASMLiteMigrationContinuityService.ComponentCustomizationSnapshot pendingSnapshot)
        {
            var beforeState = ASMLiteInstallationStateService.Resolve(avatar, null);
            if (avatar == null)
            {
                return ASMLiteLifecycleTransactionResult.Fail(
                    operation: ASMLiteLifecycleOperation.DetachedReturnToPackageManagedRecovery,
                    failedStage: ASMLiteLifecycleTransactionStage.Preflight,
                    beforeState: beforeState,
                    afterState: beforeState,
                    rollbackState: beforeState,
                    rollbackAttempted: false,
                    rollbackSucceeded: false,
                    contextPath: "avatar",
                    remediation: "Select a valid avatar descriptor before restoring package-managed mode.",
                    message: "[ASM-Lite] Detached return-to-package-managed recovery failed because the avatar descriptor was null.");
            }

            if (avatar.GetComponentInChildren<ASMLiteComponent>(true) != null)
            {
                return ASMLiteLifecycleTransactionResult.Fail(
                    operation: ASMLiteLifecycleOperation.DetachedReturnToPackageManagedRecovery,
                    failedStage: ASMLiteLifecycleTransactionStage.Preflight,
                    beforeState: beforeState,
                    afterState: beforeState,
                    rollbackState: beforeState,
                    rollbackAttempted: false,
                    rollbackSucceeded: false,
                    contextPath: avatar.gameObject.name,
                    remediation: "Use the attached return-to-package-managed flow when an ASM-Lite component is already present.",
                    message: "[ASM-Lite] Detached return-to-package-managed recovery expected no attached ASM-Lite component, but one was found.");
            }

            if (beforeState != ASMLiteInstallationState.Detached
                && beforeState != ASMLiteInstallationState.Vendorized)
            {
                return ASMLiteLifecycleTransactionResult.Fail(
                    operation: ASMLiteLifecycleOperation.DetachedReturnToPackageManagedRecovery,
                    failedStage: ASMLiteLifecycleTransactionStage.Preflight,
                    beforeState: beforeState,
                    afterState: beforeState,
                    rollbackState: beforeState,
                    rollbackAttempted: false,
                    rollbackSucceeded: false,
                    contextPath: "toolState",
                    remediation: "Run detached return only when the avatar is classified as Detached or Vendorized with no attached component.",
                    message: $"[ASM-Lite] Detached return-to-package-managed recovery expected Detached or Vendorized state but found {beforeState}.");
            }

            var budget = ASMLiteBuilder.CalculateParameterBudget(avatar, pendingSnapshot).ToDiagnostic();
            if (!budget.Success)
            {
                return ASMLiteLifecycleTransactionResult.Fail(
                    operation: ASMLiteLifecycleOperation.DetachedReturnToPackageManagedRecovery,
                    failedStage: ASMLiteLifecycleTransactionStage.Preflight,
                    beforeState: beforeState, afterState: beforeState, rollbackState: beforeState,
                    rollbackAttempted: false, rollbackSucceeded: false,
                    contextPath: budget.ContextPath, remediation: budget.Remediation,
                    message: budget.ToLogString());
            }

            const ASMLiteLifecycleOperation operation = ASMLiteLifecycleOperation.DetachedReturnToPackageManagedRecovery;
            var prefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ASMLiteAssetPaths.Prefab);
            if (prefabAsset == null || prefabAsset.GetComponent<ASMLiteComponent>() == null)
                return ASMLiteLifecycleTransactionResult.Fail(operation, ASMLiteLifecycleTransactionStage.Preflight,
                    beforeState, beforeState, beforeState, false, false, ASMLiteAssetPaths.Prefab,
                    "Restore the ASM-Lite prefab and its component before retrying detached recovery.",
                    "[ASM-Lite] Detached recovery could not load a valid ASM-Lite prefab.");

            var packageManagedSnapshot = CreatePackageManagedCustomizationSnapshot(pendingSnapshot);
            using var baseline = ASMLiteDirectDeliveryRollbackSnapshot.Capture(avatar);
            ASMLiteGeneratedAssetMirrorResult generated = null;
            ASMLiteMigrationOutcomeReport? migrationOutcome = null;
            GameObject instance = null;
            bool cleanupSucceeded = false;
            bool installPathAdoptionAttempted = false;
            bool installPathAdoptionSucceeded = false;
            var stage = ASMLiteLifecycleTransactionStage.Execute;

            ASMLiteLifecycleTransactionResult Failure(string message, string context, string remediation,
                ASMLiteBuildDiagnosticResult diagnostic = null)
            {
                var observed = ResolveToolState(avatar, instance != null ? instance.GetComponent<ASMLiteComponent>() : null);
                return ASMLiteLifecycleTransactionResult.Fail(operation, stage, beforeState, observed, observed,
                    false, false, context, remediation, message, diagnostic);
            }

            ASMLiteLifecycleTransactionResult Recover()
            {
                var cleanup = ASMLiteBuilder.CleanUpAvatarAssetsWithReport(avatar);
                cleanupSucceeded = true;
                var report = new ASMLiteBuilder.RebuildMigrationReport(0, cleanup, componentMissing: false, avatarDescriptorFound: true);
                ASMLiteMigrationContinuityService.InstallPathAdoptionResult adoption = default;
                migrationOutcome = ASMLiteMigrationContinuityService.CreateOutcomeReport(default, report, adoption);
                instance = ASMLitePrefabCreator.InstantiateForAvatar(prefabAsset, avatar, avatar.transform);
                var component = instance != null ? instance.GetComponent<ASMLiteComponent>() : null;
                if (component == null)
                    return Failure("[ASM-Lite] Could not instantiate an ASM-Lite component.", ASMLiteAssetPaths.Prefab,
                        "Inspect the prefab and retry detached recovery.");

                bool resolvedDetachedInstallPath = ASMLiteMigrationContinuityService.TryResolveInstallPathPrefixFromMoveMenu(
                    avatar,
                    pendingSnapshot.UseCustomRootName && !string.IsNullOrWhiteSpace(pendingSnapshot.CustomRootName)
                        ? pendingSnapshot.CustomRootName
                        : ASMLiteBuilder.DefaultRootControlName,
                    out string detachedInstallPrefix);

                ASMLiteMigrationContinuityService.ApplyCustomizationSnapshot(component, packageManagedSnapshot);
                if (resolvedDetachedInstallPath
                    && (!packageManagedSnapshot.UseCustomInstallPath || string.IsNullOrWhiteSpace(packageManagedSnapshot.CustomInstallPath)))
                {
                    component.useCustomInstallPath = true;
                    component.customInstallPath = detachedInstallPrefix;
                    EditorUtility.SetDirty(component);
                    adoption = new ASMLiteMigrationContinuityService.InstallPathAdoptionResult(true, detachedInstallPrefix, 0);
                }

                var adoptedInstallPath = ASMLiteMigrationContinuityService.TryAdoptInstallPathFromMoveMenu(
                    component, avatar, consumeLegacyMoveMenuHelpers: false);
                int pendingLegacyMoveMenuHelpers = ASMLiteMigrationContinuityService.CountMatchingMoveMenuHelpers(component, avatar);
                if (adoptedInstallPath.Adopted || pendingLegacyMoveMenuHelpers > 0)
                    adoption = MergeInstallPathAdoptionResult(adoption, adoptedInstallPath, removedMoveComponents: 0);
                installPathAdoptionAttempted = adoption.Adopted || pendingLegacyMoveMenuHelpers > 0;
                installPathAdoptionSucceeded = adoption.Adopted;
                migrationOutcome = ASMLiteMigrationContinuityService.CreateOutcomeReport(default, report, adoption);

                if (ShouldFailForTesting(ASMLiteLifecycleTransactionTestFailurePoint.BeforeDetachedRecoveryRoutingFinalize))
                    return Failure("[ASM-Lite] Injected detached recovery failure before install-path routing finalization completed.",
                        avatar.gameObject.name, "Disable the detached-recovery pre-finalize failure injection.");

                EditorUtility.SetDirty(component);
                PrefabUtility.RecordPrefabInstancePropertyModifications(component);
                var refresh = ASMLiteFullControllerWiring.TryRefreshLiveFullControllerWiringWithDiagnostics(instance, component, "Detached Return Recovery");
                if (!refresh.Success)
                    return Failure(refresh.Message, refresh.ContextPath, refresh.Remediation, refresh);

                // The routing helper is a sibling, not part of the temporary prefab.
                // Don't change it or consume legacy routes before graph verification.
                var build = ASMLiteGeneratedAssetBuildTransaction.Execute(component, (graph, _) => generated = graph, deferRouting: true);
                if (!build.Success)
                    return Failure(build.Message, build.ContextPath, build.Remediation, build.Diagnostic);

                stage = ASMLiteLifecycleTransactionStage.Verify;
                if (ShouldFailForTesting(ASMLiteLifecycleTransactionTestFailurePoint.DuringDetachedRecoveryVerify))
                    return Failure("[ASM-Lite] Injected detached recovery verification failure after package-managed reattachment completed.",
                        avatar.gameObject.name, "Disable the detached recovery verification failure injection.");
                if (!ASMLiteLifecycleVerification.VerifyDetachedRecoveryState(component, avatar, out string message, out string context)
                    || !ASMLiteLifecycleVerification.VerifyGeneratedAssetBackupsUnreferenced(avatar, out message, out context, generated))
                    return Failure(message, context, "Repair the generated references before retrying detached recovery.");
                using var routing = new ASMLiteBuilder.RoutingTransaction(component);
                if (!ASMLiteBuilder.TrySyncInstallPathRouting(component, routing))
                    return Failure("[ASM-Lite] Failed to finalize detached recovery routing.", avatar.gameObject.name,
                        "Repair install-path routing before retrying detached recovery.");

                if (pendingLegacyMoveMenuHelpers > 0)
                {
                    int removedMoveMenuHelpers = ASMLiteMigrationContinuityService.RemoveMatchingMoveMenuHelpers(component, avatar);
                    if (removedMoveMenuHelpers > 0)
                    {
                        adoption = MergeInstallPathAdoptionResult(adoption, default, removedMoveComponents: removedMoveMenuHelpers);
                        migrationOutcome = ASMLiteMigrationContinuityService.CreateOutcomeReport(default, report, adoption);
                    }
                }

                routing.Commit();
                return ASMLiteLifecycleTransactionResult.Pass(
                    operation: ASMLiteLifecycleOperation.DetachedReturnToPackageManagedRecovery,
                    beforeState: beforeState,
                    afterState: ASMLiteInstallationState.PackageManaged,
                    discoveredParamCount: build.DiscoveredParamCount,
                    message: $"[ASM-Lite] Detached return-to-package-managed recovery reattached package-managed ASM-Lite for '{avatar.gameObject.name}'.",
                    migrationOutcomeReport: migrationOutcome,
                    cleanupAttempted: true,
                    cleanupSucceeded: true,
                    reattachAttempted: true,
                    reattachSucceeded: true,
                    installPathAdoptionAttempted: installPathAdoptionAttempted,
                    installPathAdoptionSucceeded: installPathAdoptionSucceeded,
                    recoveredState: ASMLiteInstallationState.PackageManaged);
            }

            ASMLiteLifecycleTransactionResult result;
            try { result = Recover(); }
            catch (Exception ex) { result = Failure(ex.Message, ex.GetType().Name, "Inspect the detached recovery failure before retrying."); }
            if (result.Success)
            {
                CleanupCommittedGeneratedGraphs(avatar, "Detached recovery", generated, null);
                return result;
            }

            string rollbackError = null;
            try
            {
                if (instance != null)
                    UnityEngine.Object.DestroyImmediate(instance);
                if (generated != null)
                {
                    var restored = ASMLiteGeneratedAssetMirrorService.RollbackVendorizedMirror(generated);
                    if (!restored.Success)
                        rollbackError = restored.ToLogString();
                }
            }
            catch (Exception ex) { rollbackError = ex.Message; }

            if (!baseline.TryRestore(avatar, out string restoreContext, out string restoreRemediation))
                rollbackError ??= restoreContext + ": " + restoreRemediation;
            var recovered = ResolveToolState(avatar, avatar.GetComponentInChildren<ASMLiteComponent>(true));
            if (recovered != beforeState || instance != null)
                rollbackError ??= "The original detached delivery could not be restored. Inspect the retained assets before retrying.";
            return ASMLiteLifecycleTransactionResult.Fail(operation,
                rollbackError == null ? result.FailedStage : ASMLiteLifecycleTransactionStage.Rollback,
                beforeState, result.AfterState, recovered, true, rollbackError == null,
                result.ContextPath, rollbackError ?? result.Remediation, result.Message, result.Diagnostic,
                migrationOutcomeReport: migrationOutcome, cleanupAttempted: true, cleanupSucceeded: cleanupSucceeded,
                reattachAttempted: cleanupSucceeded, reattachSucceeded: false,
                installPathAdoptionAttempted: installPathAdoptionAttempted,
                installPathAdoptionSucceeded: installPathAdoptionSucceeded, recoveredState: recovered);
        }

        private static ASMLiteMigrationContinuityService.InstallPathAdoptionResult MergeInstallPathAdoptionResult(
            ASMLiteMigrationContinuityService.InstallPathAdoptionResult existing,
            ASMLiteMigrationContinuityService.InstallPathAdoptionResult incoming,
            int removedMoveComponents)
        {
            bool adopted = existing.Adopted || incoming.Adopted;
            string adoptedInstallPrefix = !string.IsNullOrWhiteSpace(incoming.AdoptedInstallPrefix)
                ? incoming.AdoptedInstallPrefix
                : existing.AdoptedInstallPrefix;
            int totalRemovedMoveComponents = existing.RemovedMoveComponents + incoming.RemovedMoveComponents + Math.Max(0, removedMoveComponents);
            return new ASMLiteMigrationContinuityService.InstallPathAdoptionResult(adopted, adoptedInstallPrefix, totalRemovedMoveComponents);
        }
    }
}
