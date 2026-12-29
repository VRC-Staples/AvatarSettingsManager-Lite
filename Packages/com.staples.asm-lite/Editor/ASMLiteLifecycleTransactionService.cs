using System;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace ASMLite.Editor
{
    internal enum ASMLiteLifecycleTransactionTestFailurePoint
    {
        None = 0,
        AfterDescriptorRetarget = 1,
        AfterLiveFullControllerRetarget = 2,
        DuringVendorizeVerify = 3,
        DuringReturnVerify = 4,
        AfterDetachExecute = 5,
        DuringDetachVerify = 6,
        DuringVendorizeDetachVerify = 7,
        DuringDetachedRecoveryVerify = 8,
        BeforeDetachedRecoveryRoutingFinalize = 9,
        ThrowAfterDetachExecute = 10,
    }

    // Build success and transaction completion differ when staging or restoration fails.
    internal readonly struct ASMLiteRebuildResult
    {
        internal ASMLiteRebuildResult(
            bool completed,
            int discoveredParamCount,
            ASMLiteBuilder.RebuildMigrationReport migrationReport,
            Exception exception = null)
        {
            Completed = completed;
            DiscoveredParamCount = discoveredParamCount;
            MigrationReport = migrationReport;
            Exception = exception;
        }

        internal bool Completed { get; }
        internal int DiscoveredParamCount { get; }
        internal ASMLiteBuilder.RebuildMigrationReport MigrationReport { get; }
        internal Exception Exception { get; }
    }

    internal static partial class ASMLiteLifecycleTransactionService
    {
        private static ASMLiteLifecycleTransactionTestFailurePoint s_testFailurePoint;

        internal static IDisposable PushFailurePointForTesting(ASMLiteLifecycleTransactionTestFailurePoint failurePoint)
        {
            var previous = s_testFailurePoint;
            s_testFailurePoint = failurePoint;
            return new ScopedFailurePoint(() => s_testFailurePoint = previous);
        }

        private static void CleanupCommittedGeneratedGraphs(VRCAvatarDescriptor avatar, string operation,
            ASMLiteGeneratedAssetMirrorResult delivery, ASMLiteGeneratedAssetMirrorResult working)
        {
            if (delivery == null && working == null) return;
            void Report(ASMLiteGeneratedAssetMirrorResult graph, string problem)
            {
                if (string.IsNullOrEmpty(graph?.BackupPath)) return;
                Debug.LogWarning($"[ASM-Lite] {operation} committed; recovery backup cleanup incomplete at '{graph.BackupPath}'. {problem}"
                    + (System.IO.Directory.Exists(graph.BackupPath) ? " Recovery backup retained." : " No backup remains at that path."));
            }
            try
            {
                var cleanup = ASMLiteGeneratedAssetMirrorService.FinalizeVendorizedMirrors(avatar, delivery, working);
                if (!cleanup.First.Success) Report(delivery, cleanup.First.ToLogString());
                if (!cleanup.Second.Success) Report(working, cleanup.Second.ToLogString());
            }
            catch (Exception ex)
            {
                Report(delivery, ex.Message);
                Report(working, ex.Message);
            }
        }

        internal static bool TryRefreshLiveInstallPathPrefix(ASMLiteComponent component, string contextLabel, ASMLiteBuilder.RoutingTransaction routing = null)
        {
            if (component == null)
            {
                Debug.LogError($"[ASM-Lite] {contextLabel}: Cannot refresh install-path routing because the ASM-Lite component was null.");
                return false;
            }

            if (!ASMLiteFullControllerWiring.HasLiveVrcFuryComponent(component))
            {
                bool repaired = ASMLiteFullControllerWiring.TryRefreshLiveFullControllerWiring(
                    component.gameObject,
                    component,
                    contextLabel + " Auto-Heal");
                if (!repaired || !ASMLiteFullControllerWiring.HasLiveVrcFuryComponent(component))
                {
                    Debug.LogError($"[ASM-Lite] {contextLabel}: Expected VF.Model.VRCFury component was not found on '{component.gameObject.name}'.");
                    return false;
                }

                Debug.LogWarning($"[ASM-Lite] {contextLabel}: VF.Model.VRCFury component was missing on '{component.gameObject.name}'. Live FullController wiring was repaired automatically.");
            }

            if (!ASMLiteBuilder.TrySyncInstallPathRouting(component, routing))
            {
                Debug.LogError($"[ASM-Lite] {contextLabel}: Failed to refresh install-path routing on '{component.gameObject.name}'.");
                return false;
            }

            var effectivePrefix = ASMLiteFullControllerInstallPathHelper.ResolveEffectivePrefix(component);
            if (string.IsNullOrEmpty(effectivePrefix))
                Debug.Log($"[ASM-Lite] {contextLabel}: refreshed install-path routing to root on '{component.gameObject.name}'.");
            else
                Debug.Log($"[ASM-Lite] {contextLabel}: refreshed install-path routing to '{effectivePrefix}' on '{component.gameObject.name}'.");

            return true;
        }

        internal static bool TryRetargetLiveFullControllerGeneratedAssets(ASMLiteComponent component, string generatedDir)
        {
            var result = ASMLiteFullControllerWiring.TryRetargetLiveFullControllerGeneratedAssetsWithDiagnostics(component, generatedDir, "Retarget Generated Assets");
            if (!result.Success)
                Debug.LogError(result.ToLogString());

            return result.Success;
        }

        internal static ASMLiteLifecycleTransactionResult ExecuteDetachToDirectDelivery(ASMLiteComponent component, VRCAvatarDescriptor avatar)
        {
            var beforeState = ResolveToolState(avatar, component);
            if (component == null || avatar == null)
            {
                return ASMLiteLifecycleTransactionResult.Fail(
                    operation: ASMLiteLifecycleOperation.DetachToDirectDelivery,
                    failedStage: ASMLiteLifecycleTransactionStage.Preflight,
                    beforeState: beforeState,
                    afterState: beforeState,
                    rollbackState: beforeState,
                    rollbackAttempted: false,
                    rollbackSucceeded: false,
                    contextPath: component == null ? "component" : "avatar",
                    remediation: "Pass a valid ASM-Lite component and avatar descriptor before detaching to direct delivery.",
                    message: "[ASM-Lite] Detach transaction failed because component or avatar context was missing.");
            }

            if (beforeState != ASMLiteInstallationState.PackageManaged
                && beforeState != ASMLiteInstallationState.Vendorized)
            {
                return ASMLiteLifecycleTransactionResult.Fail(
                    operation: ASMLiteLifecycleOperation.DetachToDirectDelivery,
                    failedStage: ASMLiteLifecycleTransactionStage.Preflight,
                    beforeState: beforeState,
                    afterState: beforeState,
                    rollbackState: beforeState,
                    rollbackAttempted: false,
                    rollbackSucceeded: false,
                    contextPath: "toolState",
                    remediation: "Run detach only when ASM-Lite is attached in package-managed or vendorized mode.",
                    message: $"[ASM-Lite] Detach transaction expected PackageManaged or Vendorized state but found {beforeState}.");
            }

            if (!ASMLiteBuilder.TryPreflightDirectDelivery(avatar, out string preflightDetail))
                return ASMLiteLifecycleTransactionResult.Fail(
                    ASMLiteLifecycleOperation.DetachToDirectDelivery, ASMLiteLifecycleTransactionStage.Preflight,
                    beforeState, beforeState, beforeState, rollbackAttempted: false, rollbackSucceeded: false,
                    contextPath: avatar.gameObject.name, remediation: "Provide complete descriptor assets and a free menu control before detaching.",
                    message: preflightDetail);

            return ExecuteDirectDelivery(component, avatar, beforeState, ASMLiteLifecycleOperation.DetachToDirectDelivery);
        }

        internal static ASMLiteLifecycleTransactionResult ExecuteVendorizeAndDetach(ASMLiteComponent component, VRCAvatarDescriptor avatar)
        {
            var beforeState = ResolveToolState(avatar, component);
            if (component == null || avatar == null)
            {
                return ASMLiteLifecycleTransactionResult.Fail(
                    operation: ASMLiteLifecycleOperation.VendorizeAndDetach,
                    failedStage: ASMLiteLifecycleTransactionStage.Preflight,
                    beforeState: beforeState,
                    afterState: beforeState,
                    rollbackState: beforeState,
                    rollbackAttempted: false,
                    rollbackSucceeded: false,
                    contextPath: component == null ? "component" : "avatar",
                    remediation: "Pass a valid ASM-Lite component and avatar descriptor before vendorizing and detaching.",
                    message: "[ASM-Lite] Vendorize + detach transaction failed because component or avatar context was missing.");
            }

            if (beforeState != ASMLiteInstallationState.PackageManaged
                && beforeState != ASMLiteInstallationState.Vendorized)
            {
                return ASMLiteLifecycleTransactionResult.Fail(
                    operation: ASMLiteLifecycleOperation.VendorizeAndDetach,
                    failedStage: ASMLiteLifecycleTransactionStage.Preflight,
                    beforeState: beforeState,
                    afterState: beforeState,
                    rollbackState: beforeState,
                    rollbackAttempted: false,
                    rollbackSucceeded: false,
                    contextPath: "toolState",
                    remediation: "Run vendorize + detach only when ASM-Lite is attached in package-managed or vendorized mode.",
                    message: $"[ASM-Lite] Vendorize + detach expected PackageManaged or Vendorized state but found {beforeState}.");
            }

            if (!ASMLiteBuilder.TryPreflightDirectDelivery(avatar, out string preflightDetail))
                return ASMLiteLifecycleTransactionResult.Fail(
                    ASMLiteLifecycleOperation.VendorizeAndDetach, ASMLiteLifecycleTransactionStage.Preflight,
                    beforeState, beforeState, beforeState, rollbackAttempted: false, rollbackSucceeded: false,
                    contextPath: avatar.gameObject.name, remediation: "Provide complete descriptor assets and a free menu control before vendorizing and detaching.",
                    message: preflightDetail);

            return ExecuteDirectDelivery(component, avatar, beforeState, ASMLiteLifecycleOperation.VendorizeAndDetach);
        }

        private static ASMLiteLifecycleTransactionResult ExecuteDirectDelivery(ASMLiteComponent component,
            VRCAvatarDescriptor avatar, ASMLiteInstallationState beforeState, ASMLiteLifecycleOperation operation)
        {
            bool vendorize = operation == ASMLiteLifecycleOperation.VendorizeAndDetach;
            var expectedState = ResolveDetachSuccessState(beforeState, vendorize);
            var componentSnapshot = ASMLiteMigrationContinuityService.CaptureCustomizationSnapshot(component);
            var packageOutputSnapshot = ASMLitePackageGeneratedOutputSnapshot.Capture();
            using var snapshot = ASMLiteDirectDeliveryRollbackSnapshot.Capture(avatar);
            using var routing = new ASMLiteBuilder.RoutingTransaction(component);
            var pending = vendorize && beforeState == ASMLiteInstallationState.PackageManaged ? new PendingVendorize() : null;
            string retry = vendorize
                ? "Restore the attached ASM-Lite state before retrying vendorize + detach."
                : "Restore the attached ASM-Lite state before retrying detach.";
            ASMLiteDirectDeliveryTransactionResult delivery;
            try
            {
                if (pending != null)
                {
                    var vendorizeResult = VendorizeAttached(component, avatar, pending, routing);
                    if (!vendorizeResult.Success)
                    {
                        // The child still owned and rolled back its graphs.
                        var failure = vendorizeResult.WithOperation(operation,
                            "[ASM-Lite] Vendorize + detach could not complete because the attached vendorize stage failed.");
                        return CompleteAttachedVendorizeWithPackageOutputRestore(packageOutputSnapshot, failure, component, avatar);
                    }
                }

                delivery = ASMLiteDirectDeliveryTransaction.Execute(component, avatar,
                    new ASMLiteDirectDeliveryTransactionPlan(
                        expectedState, component.vendorizedGeneratedAssetsPath,
                        retargetDescriptorToVendorized: expectedState == ASMLiteInstallationState.Vendorized,
                        verifyFailurePoint: vendorize ? ASMLiteLifecycleTransactionTestFailurePoint.DuringVendorizeDetachVerify
                            : ASMLiteLifecycleTransactionTestFailurePoint.DuringDetachVerify,
                        executeFailureRemediation: retry,
                        afterApplyFailureMessage: vendorize
                            ? "[ASM-Lite] Injected vendorize + detach failure after direct-delivery content was applied but before destroy-time verification completed."
                            : "[ASM-Lite] Injected detach failure after direct-delivery content was applied but before destroy-time verification completed.",
                        afterApplyFailureRemediation: "Disable the detach failure injection after validating rollback behavior.",
                        verifyFailureMessage: vendorize
                            ? "[ASM-Lite] Injected vendorize + detach verification failure after direct-delivery content was applied to vendorized assets."
                            : "[ASM-Lite] Injected detach verification failure after direct-delivery content was applied.",
                        verifyFailureRemediation: "Disable the detach verification failure injection after validating rollback behavior.",
                        verificationFailureRemediation: retry,
                        verifyFailureContextUsesVendorizedDir: vendorize),
                    ShouldFailForTesting);
                if (delivery.Success && pending != null && !ASMLiteLifecycleVerification.VerifyGeneratedAssetBackupsUnreferenced(
                    avatar, out string blocked, out string backup, pending.Delivery, pending.Working))
                    delivery = ASMLiteDirectDeliveryTransactionResult.Fail(ASMLiteLifecycleTransactionStage.Verify,
                        blocked, backup, retry, expectedState);
            }
            catch (Exception ex)
            {
                string label = vendorize ? "Vendorize + detach" : "Detach";
                delivery = ASMLiteDirectDeliveryTransactionResult.Fail(
                    ex is ASMLiteDirectDeliveryRollbackException ? ASMLiteLifecycleTransactionStage.Rollback : ASMLiteLifecycleTransactionStage.Execute,
                    $"[ASM-Lite] {label} transaction threw an exception: {ex.Message}", ex.GetType().Name, retry, expectedState);
            }

            if (!delivery.Success)
            {
                // Folder rollback is destructive and must not be retried if reference restoration throws.
                ASMLiteLifecycleTransactionResult failure;
                try
                {
                    failure = FailDetachAndRollback(component, avatar, beforeState, snapshot, componentSnapshot,
                        delivery, operation, pending);
                }
                catch (Exception ex)
                {
                    var state = ResolveToolState(avatar, component);
                    failure = ASMLiteLifecycleTransactionResult.Fail(operation, ASMLiteLifecycleTransactionStage.Rollback,
                        beforeState, state, state, rollbackAttempted: true, rollbackSucceeded: false,
                        contextPath: ex.GetType().Name, remediation: "Check retained backups before retrying. " + ex.Message,
                        message: delivery.Message);
                }
                return CompleteAttachedVendorizeWithPackageOutputRestore(packageOutputSnapshot, failure, component, avatar);
            }

            routing.Commit();
            if (pending != null)
            {
                CleanupCommittedGeneratedGraphs(avatar, "Vendorize + detach", pending.Delivery, pending.Working);
            }
            return ASMLiteLifecycleTransactionResult.Pass(operation, beforeState, delivery.ExpectedDetachedState,
                discoveredParamCount: -1, message: $"[ASM-Lite] {delivery.Detail}");
        }

        private static ASMLiteLifecycleTransactionResult FailDetachAndRollback(
            ASMLiteComponent component,
            VRCAvatarDescriptor avatar,
            ASMLiteInstallationState beforeState,
            ASMLiteDirectDeliveryRollbackSnapshot snapshot,
            ASMLiteMigrationContinuityService.ComponentCustomizationSnapshot componentSnapshot,
            ASMLiteDirectDeliveryTransactionResult deliveryFailure,
            ASMLiteLifecycleOperation operation,
            PendingVendorize pending)
        {
            string contextPath = deliveryFailure.ContextPath;
            string remediation = deliveryFailure.Remediation;
            // Restore the actual folders, not a rebuild: both the working graph and any
            // pre-existing, unreferenced delivery mirror have independent GUIDs.
            ASMLiteGeneratedAssetMirrorResult mirrorFailure = null;
            if (pending?.Delivery != null)
            {
                var delivery = ASMLiteGeneratedAssetMirrorService.RollbackVendorizedMirror(pending.Delivery);
                var working = ASMLiteGeneratedAssetMirrorService.RollbackVendorizedMirror(pending.Working);
                if (!delivery.Success || !working.Success)
                {
                    mirrorFailure = !delivery.Success ? delivery : working;
                    contextPath = "Delivery: " + pending.Delivery.BackupPath + "; working: " + pending.Working.BackupPath;
                    remediation = mirrorFailure.Remediation;
                }
            }

            bool restored = snapshot.TryRestore(avatar, out string restoreContext, out string restoreRemediation);
            if (component != null)
            {
                ASMLiteMigrationContinuityService.ApplyCustomizationSnapshot(component, componentSnapshot);
                EditorUtility.SetDirty(component);
                PrefabUtility.RecordPrefabInstancePropertyModifications(component);
                AssetDatabase.SaveAssets();
            }
            var liveRestore = pending?.Delivery != null
                ? ASMLiteFullControllerWiring.TryRestoreLiveFullControllerReferenceSnapshot(
                    component, pending.OriginalReferences, "Vendorize + detach rollback")
                : ASMLiteBuildDiagnosticResult.Pass();

            bool rollbackSucceeded = deliveryFailure.FailedStage != ASMLiteLifecycleTransactionStage.Rollback
                && mirrorFailure == null && restored && liveRestore.Success;
            if (mirrorFailure == null && !restored)
            {
                contextPath = restoreContext;
                remediation = restoreRemediation;
            }
            else if (mirrorFailure == null && !liveRestore.Success)
            {
                contextPath = liveRestore.ContextPath;
                remediation = liveRestore.Remediation;
            }
            if (rollbackSucceeded && !ASMLiteLifecycleVerification.VerifyAttachedStateAfterDetachRollback(
                    component, avatar, beforeState, componentSnapshot.VendorizedGeneratedAssetsPath,
                    snapshot.DetachedBaselineState, out string verifyMessage, out string verifyContext))
            {
                rollbackSucceeded = false;
                contextPath = verifyContext;
                remediation = verifyMessage;
            }

            var recoveredState = ASMLiteInstallationStateService.Resolve(avatar, null);
            return ASMLiteLifecycleTransactionResult.Fail(
                operation: operation,
                failedStage: rollbackSucceeded ? deliveryFailure.FailedStage : ASMLiteLifecycleTransactionStage.Rollback,
                beforeState: beforeState,
                afterState: recoveredState,
                rollbackState: ResolveToolState(avatar, component),
                rollbackAttempted: true,
                rollbackSucceeded: rollbackSucceeded,
                contextPath: contextPath,
                remediation: remediation,
                message: deliveryFailure.Message,
                mirrorResult: mirrorFailure,
                recoveredState: recoveredState);
        }

        private static ASMLiteInstallationState ResolveDetachSuccessState(ASMLiteInstallationState beforeState, bool vendorizeToAssets)
        {
            if (vendorizeToAssets || beforeState == ASMLiteInstallationState.Vendorized)
                return ASMLiteInstallationState.Vendorized;

            return ASMLiteInstallationState.Detached;
        }

        private static ASMLiteBuildDiagnosticResult BuildRollbackDiagnostic(
            ASMLiteBuildDiagnosticResult originalDiagnostic,
            ASMLiteBuildDiagnosticResult rollbackDiagnostic,
            bool rollbackSucceeded)
        {
            if (originalDiagnostic != null && !originalDiagnostic.Success)
            {
                if (!rollbackSucceeded && rollbackDiagnostic != null && !rollbackDiagnostic.Success)
                {
                    return ASMLiteBuildDiagnosticResult.Fail(
                        code: originalDiagnostic.Code,
                        contextPath: originalDiagnostic.ContextPath,
                        remediation: originalDiagnostic.Remediation,
                        message: originalDiagnostic.Message,
                        innerDiagnostic: rollbackDiagnostic);
                }

                return originalDiagnostic;
            }

            if (rollbackDiagnostic != null && !rollbackDiagnostic.Success)
                return rollbackDiagnostic;

            return ASMLiteBuildDiagnosticResult.Pass();
        }

        private static ASMLiteMigrationContinuityService.ComponentCustomizationSnapshot CreatePackageManagedCustomizationSnapshot(
            ASMLiteMigrationContinuityService.ComponentCustomizationSnapshot snapshot)
        {
            return new ASMLiteMigrationContinuityService.ComponentCustomizationSnapshot(
                snapshot.SlotCount,
                snapshot.IconMode,
                snapshot.SelectedGearIndex,
                snapshot.ActionIconMode,
                snapshot.CustomSaveIcon,
                snapshot.CustomLoadIcon,
                snapshot.CustomClearIcon,
                snapshot.UseCustomSlotIcons,
                snapshot.CustomIcons,
                snapshot.UseCustomRootIcon,
                snapshot.CustomRootIcon,
                snapshot.UseCustomRootName,
                snapshot.CustomRootName,
                snapshot.CustomPresetNames,
                snapshot.CustomPresetNameFormat,
                snapshot.CustomSaveLabel,
                snapshot.CustomLoadLabel,
                snapshot.CustomClearPresetLabel,
                snapshot.CustomConfirmLabel,
                snapshot.UseCustomInstallPath,
                snapshot.CustomInstallPath,
                snapshot.UseParameterExclusions,
                snapshot.ExcludedParameterNames,
                snapshot.IncludeGoGoLocoEmoteParameters,
                useVendorizedGeneratedAssets: false,
                vendorizedGeneratedAssetsPath: string.Empty);
        }

        private static ComponentVendorizedStateSnapshot CaptureComponentVendorizedState(ASMLiteComponent component)
        {
            return new ComponentVendorizedStateSnapshot(
                component != null && component.useVendorizedGeneratedAssets,
                NormalizeOptionalPath(component != null ? component.vendorizedGeneratedAssetsPath : string.Empty));
        }

        private static void ApplyComponentVendorizedState(ASMLiteComponent component, bool useVendorizedGeneratedAssets, string vendorizedGeneratedAssetsPath)
        {
            if (component == null)
                return;

            component.useVendorizedGeneratedAssets = useVendorizedGeneratedAssets;
            component.vendorizedGeneratedAssetsPath = NormalizeOptionalPath(vendorizedGeneratedAssetsPath);
            EditorUtility.SetDirty(component);
            PrefabUtility.RecordPrefabInstancePropertyModifications(component);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        private static ASMLiteInstallationState ResolveToolState(VRCAvatarDescriptor avatar, ASMLiteComponent component)
        {
            return ASMLiteInstallationStateService.Resolve(avatar, component);
        }

        private static ASMLiteLifecycleTransactionStage MapMirrorStage(ASMLiteGeneratedAssetMirrorStage mirrorStage)
        {
            switch (mirrorStage)
            {
                case ASMLiteGeneratedAssetMirrorStage.Preflight:
                    return ASMLiteLifecycleTransactionStage.Preflight;
                case ASMLiteGeneratedAssetMirrorStage.Verify:
                    return ASMLiteLifecycleTransactionStage.Verify;
                case ASMLiteGeneratedAssetMirrorStage.Rollback:
                    return ASMLiteLifecycleTransactionStage.Rollback;
                default:
                    return ASMLiteLifecycleTransactionStage.Execute;
            }
        }

        private static bool TryRefreshLiveInstallPathRouting(ASMLiteComponent component, string contextLabel, ASMLiteBuilder.RoutingTransaction routing, out string failureMessage)
        {
            failureMessage = string.Empty;
            if (component == null)
            {
                failureMessage = $"[ASM-Lite] {contextLabel}: Cannot refresh install-path routing because the ASM-Lite component was null.";
                return false;
            }

            var refreshResult = ASMLiteFullControllerWiring.TryRefreshLiveFullControllerWiringWithDiagnostics(
                component.gameObject,
                component,
                contextLabel + " Auto-Heal");
            if (!refreshResult.Success)
            {
                failureMessage = refreshResult.Message;
                return false;
            }

            if (!ASMLiteBuilder.TrySyncInstallPathRouting(component, routing))
            {
                failureMessage = $"[ASM-Lite] {contextLabel}: Failed to refresh install-path routing on '{component.gameObject.name}'.";
                return false;
            }

            return true;
        }
        private static string NormalizeOptionalPath(string path)
        {
            return string.IsNullOrWhiteSpace(path)
                ? string.Empty
                : path.Replace('\\', '/').TrimEnd('/');
        }

        private static bool ShouldFailForTesting(ASMLiteLifecycleTransactionTestFailurePoint failurePoint)
        {
            return s_testFailurePoint == failurePoint;
        }

        private readonly struct ComponentVendorizedStateSnapshot
        {
            internal ComponentVendorizedStateSnapshot(bool useVendorizedGeneratedAssets, string vendorizedGeneratedAssetsPath)
            {
                UseVendorizedGeneratedAssets = useVendorizedGeneratedAssets;
                VendorizedGeneratedAssetsPath = vendorizedGeneratedAssetsPath ?? string.Empty;
            }

            internal bool UseVendorizedGeneratedAssets { get; }
            internal string VendorizedGeneratedAssetsPath { get; }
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
