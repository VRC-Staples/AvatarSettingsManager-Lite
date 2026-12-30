using System;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace ASMLite.Editor
{
    internal static partial class ASMLiteLifecycleTransactionService
    {
        private sealed class PendingVendorize
        {
            internal ASMLiteGeneratedAssetMirrorResult Delivery;
            internal ASMLiteGeneratedAssetMirrorResult Working;
            internal ASMLiteFullControllerReferenceSnapshot OriginalReferences;
        }

        internal static ASMLiteLifecycleTransactionResult ExecuteAttachedVendorize(ASMLiteComponent component, VRCAvatarDescriptor avatar)
        {
            using var routing = new ASMLiteBuilder.RoutingTransaction(component);
            var result = VendorizeAttached(component, avatar, null, routing);
            if (result.Success) routing.Commit();
            return result;
        }

        private static ASMLiteLifecycleTransactionResult VendorizeAttached(
            ASMLiteComponent component, VRCAvatarDescriptor avatar, PendingVendorize pending, ASMLiteBuilder.RoutingTransaction routing)
        {
            var beforeState = ResolveToolState(avatar, component);
            if (component == null || avatar == null)
            {
                return ASMLiteLifecycleTransactionResult.Fail(
                    operation: ASMLiteLifecycleOperation.AttachedVendorize,
                    failedStage: ASMLiteLifecycleTransactionStage.Preflight,
                    beforeState: beforeState,
                    afterState: beforeState,
                    rollbackState: beforeState,
                    rollbackAttempted: false,
                    rollbackSucceeded: false,
                    contextPath: component == null ? "component" : "avatar",
                    remediation: "Pass a valid ASM-Lite component and avatar descriptor before vendorizing.",
                    message: "[ASM-Lite] Attached vendorize transaction failed because component or avatar context was missing.");
            }

            if (beforeState != ASMLiteInstallationState.PackageManaged)
            {
                return ASMLiteLifecycleTransactionResult.Fail(
                    operation: ASMLiteLifecycleOperation.AttachedVendorize,
                    failedStage: ASMLiteLifecycleTransactionStage.Preflight,
                    beforeState: beforeState,
                    afterState: beforeState,
                    rollbackState: beforeState,
                    rollbackAttempted: false,
                    rollbackSucceeded: false,
                    contextPath: "toolState",
                    remediation: "Run attached vendorize only when ASM-Lite is attached in package-managed mode.",
                    message: $"[ASM-Lite] Attached vendorize transaction expected PackageManaged state but found {beforeState}.");
            }

            var originalComponentState = CaptureComponentVendorizedState(component);
            ASMLiteGeneratedAssetMirrorResult mirrorResult = null;
            int discoveredParamCount = -1;
            ASMLitePackageGeneratedOutputSnapshot packageOutputSnapshot = null;
            ASMLiteGeneratedAssetMirrorResult retainedWorkingGraph = null;
            ASMLiteFullControllerReferenceSnapshot previousWorkingReferences = default;
            using var descriptorBaseline = ASMLiteDirectDeliveryRollbackSnapshot.Capture(avatar);
            var initialReferenceCapture = ASMLiteFullControllerWiring.TryCaptureLiveFullControllerReferenceSnapshot(
                component, "Vendorize rollback baseline", out var initialReferences);

            ASMLiteLifecycleTransactionResult Complete(
                ASMLitePackageGeneratedOutputSnapshot snapshot,
                ASMLiteLifecycleTransactionResult result,
                ASMLiteComponent currentComponent,
                VRCAvatarDescriptor currentAvatar)
            {
                bool completing = result.Success;
                result = CompleteAttachedVendorizeWithPackageOutputRestore(snapshot, result, currentComponent, currentAvatar);
                if (completing)
                {
                    if (result.Success)
                    {
                        // Package reimport must not invalidate the selected graph. Both backups still exist.
                        if (!ASMLiteLifecycleVerification.VerifyAttachedVendorizeState(currentComponent, currentAvatar,
                            mirrorResult.TargetPath, out string message, out string context))
                            throw new InvalidOperationException(message + " Context: '" + context + "'.");

                        if (pending == null && !ASMLiteLifecycleVerification.VerifyGeneratedAssetBackupsUnreferenced(
                            currentAvatar, out message, out context, mirrorResult, retainedWorkingGraph))
                            throw new InvalidOperationException(message + " Context: '" + context + "'.");

                        // Composite delivery owns both backups until detach has passed verification.
                        if (pending != null)
                        {
                            pending.Delivery = mirrorResult;
                            pending.Working = retainedWorkingGraph;
                            pending.OriginalReferences = previousWorkingReferences;
                        }
                        else
                        {
                            CleanupCommittedGeneratedGraphs(currentAvatar, "Attached vendorize", mirrorResult, retainedWorkingGraph);
                        }
                        retainedWorkingGraph = null;
                        return result;
                    }

                    result = FailAttachedVendorizeAndRollback(
                        currentComponent, currentAvatar, beforeState, originalComponentState, mirrorResult,
                        result.Message, result.ContextPath, result.Remediation, result.FailedStage,
                        discoveredParamCount, result.Diagnostic);
                }
                if (retainedWorkingGraph == null)
                {
                    if (!result.Success && initialReferenceCapture.Success)
                    {
                        bool descriptorRestored = descriptorBaseline.TryRestore(currentAvatar, out string context, out string remediation);
                        var liveRestore = ASMLiteFullControllerWiring.TryRestoreLiveFullControllerReferenceSnapshot(
                            currentComponent, initialReferences, "Vendorize pre-retention rollback");
                        if (!descriptorRestored || !liveRestore.Success)
                            result = ASMLiteLifecycleTransactionResult.Fail(
                                ASMLiteLifecycleOperation.AttachedVendorize, ASMLiteLifecycleTransactionStage.Rollback,
                                beforeState, ResolveToolState(currentAvatar, currentComponent), ResolveToolState(currentAvatar, currentComponent),
                                rollbackAttempted: true, rollbackSucceeded: false,
                                contextPath: descriptorRestored ? liveRestore.ContextPath : context,
                                remediation: descriptorRestored ? liveRestore.Remediation : remediation,
                                message: "[ASM-Lite] Vendorize pre-retention reference rollback failed.",
                                discoveredParamCount: discoveredParamCount);
                        result = CompleteAttachedVendorizeWithPackageOutputRestore(snapshot, result, currentComponent, currentAvatar);
                    }
                    return result;
                }

                var graph = retainedWorkingGraph;
                var graphResult = ASMLiteGeneratedAssetMirrorService.RollbackVendorizedMirror(graph);
                retainedWorkingGraph = null;
                if (!graphResult.Success)
                    return CompleteAttachedVendorizeWithPackageOutputRestore(snapshot, ASMLiteLifecycleTransactionResult.Fail(
                        ASMLiteLifecycleOperation.AttachedVendorize, ASMLiteLifecycleTransactionStage.Rollback,
                        beforeState, ResolveToolState(currentAvatar, currentComponent), ResolveToolState(currentAvatar, currentComponent),
                        rollbackAttempted: true, rollbackSucceeded: false,
                        contextPath: graph.BackupPath + (mirrorResult != null && !string.IsNullOrEmpty(mirrorResult.BackupPath)
                            && AssetDatabase.IsValidFolder(mirrorResult.BackupPath)
                            ? "; " + mirrorResult.BackupPath : string.Empty), remediation: graphResult.Remediation,
                        message: graphResult.Message,
                        diagnostic: BuildRollbackDiagnostic(result.Diagnostic,
                            ASMLiteBuildDiagnosticResult.Fail(string.Empty, graph.BackupPath, graphResult.Remediation, graphResult.Message), false),
                        mirrorResult: graphResult, discoveredParamCount: discoveredParamCount), currentComponent, currentAvatar);

                if (!result.Success)
                {
                    bool descriptorRestored = descriptorBaseline.TryRestore(currentAvatar, out string context, out string remediation);
                    var liveRestore = ASMLiteFullControllerWiring.TryRestoreLiveFullControllerReferenceSnapshot(
                        currentComponent, previousWorkingReferences,
                        "Vendorize working-graph rollback");
                    if (!descriptorRestored || !liveRestore.Success)
                        result = ASMLiteLifecycleTransactionResult.Fail(
                            ASMLiteLifecycleOperation.AttachedVendorize, ASMLiteLifecycleTransactionStage.Rollback,
                            beforeState, ResolveToolState(currentAvatar, currentComponent), ResolveToolState(currentAvatar, currentComponent),
                            rollbackAttempted: true, rollbackSucceeded: false,
                            contextPath: descriptorRestored ? liveRestore.ContextPath : context,
                            remediation: descriptorRestored ? liveRestore.Remediation : remediation,
                            message: "[ASM-Lite] Vendorize working-graph reference rollback failed.",
                            mirrorResult: graphResult, discoveredParamCount: discoveredParamCount);
                    // Live restoration saves assets. Restore protected package bytes last.
                    result = CompleteAttachedVendorizeWithPackageOutputRestore(snapshot, result, currentComponent, currentAvatar);
                }
                return result;
            }

            if (!TryRefreshLiveInstallPathRouting(component, "Vendorize Transaction", routing, out string installPathFailure))
            {
                return ASMLiteLifecycleTransactionResult.Fail(
                    operation: ASMLiteLifecycleOperation.AttachedVendorize,
                    failedStage: ASMLiteLifecycleTransactionStage.Preflight,
                    beforeState: beforeState,
                    afterState: ResolveToolState(avatar, component),
                    rollbackState: ResolveToolState(avatar, component),
                    rollbackAttempted: false,
                    rollbackSucceeded: false,
                    contextPath: component.gameObject.name,
                    remediation: "Repair live install-path routing before vendorizing attached generated assets.",
                    message: installPathFailure);
            }

            try
            {
                packageOutputSnapshot = ASMLitePackageGeneratedOutputSnapshot.Capture();
                var buildResult = ASMLiteGeneratedAssetBuildTransaction.Execute(component, (graph, references) =>
                {
                    retainedWorkingGraph = graph;
                    previousWorkingReferences = initialReferenceCapture.Success ? initialReferences : references;
                }, deferRouting: true);
                discoveredParamCount = buildResult.DiscoveredParamCount;
                if (!buildResult.Success)
                {
                    return Complete(
                        packageOutputSnapshot,
                        ASMLiteLifecycleTransactionResult.Fail(
                        operation: ASMLiteLifecycleOperation.AttachedVendorize,
                        failedStage: ASMLiteLifecycleTransactionStage.Preflight,
                        beforeState: beforeState,
                        afterState: ResolveToolState(avatar, component),
                        rollbackState: ResolveToolState(avatar, component),
                        rollbackAttempted: false,
                        rollbackSucceeded: false,
                        contextPath: string.IsNullOrWhiteSpace(buildResult.ContextPath) ? ASMLiteAssetPaths.GeneratedDir : buildResult.ContextPath,
                        remediation: string.IsNullOrWhiteSpace(buildResult.Remediation) ? "Fix the build diagnostic before retrying attached vendorize." : buildResult.Remediation,
                        message: string.IsNullOrWhiteSpace(buildResult.Message) ? "[ASM-Lite] Attached vendorize transaction failed because Build() did not succeed." : buildResult.Message,
                        diagnostic: buildResult.Diagnostic,
                        discoveredParamCount: discoveredParamCount),
                        component,
                        avatar);
                }

                mirrorResult = ASMLiteGeneratedAssetMirrorService.StageVendorizedMirror(avatar, ASMLiteAssetPaths.ResolveGeneratedDirectory(component));
                if (!mirrorResult.Success)
                {
                    return Complete(
                        packageOutputSnapshot,
                        ASMLiteLifecycleTransactionResult.Fail(
                            operation: ASMLiteLifecycleOperation.AttachedVendorize,
                            failedStage: MapMirrorStage(mirrorResult.FailedStage),
                            beforeState: beforeState,
                            afterState: ResolveToolState(avatar, component),
                            rollbackState: ResolveToolState(avatar, component),
                            rollbackAttempted: mirrorResult.RollbackAttempted,
                            rollbackSucceeded: mirrorResult.RollbackSucceeded,
                            contextPath: mirrorResult.ContextPath,
                            remediation: mirrorResult.Remediation,
                            message: mirrorResult.Message,
                            mirrorResult: mirrorResult,
                            discoveredParamCount: discoveredParamCount),
                        component,
                        avatar);
                }

                var descriptorResult = ASMLiteGeneratedAssetMirrorService.RetargetAvatarGeneratedAssetsToVendorized(avatar, mirrorResult.TargetPath);
                if (!descriptorResult.Success)
                {
                    return Complete(
                        packageOutputSnapshot,
                        FailAttachedVendorizeAndRollback(
                        component,
                        avatar,
                        beforeState,
                        originalComponentState,
                        mirrorResult,
                        descriptorResult.Message,
                        descriptorResult.ContextPath,
                        descriptorResult.Remediation,
                        ASMLiteLifecycleTransactionStage.Execute,
                        discoveredParamCount,
                        diagnostic: null,
                        mirrorDetail: descriptorResult),
                        component,
                        avatar);
                }

                if (ShouldFailForTesting(ASMLiteLifecycleTransactionTestFailurePoint.AfterDescriptorRetarget))
                {
                    return Complete(
                        packageOutputSnapshot,
                        FailAttachedVendorizeAndRollback(
                        component,
                        avatar,
                        beforeState,
                        originalComponentState,
                        mirrorResult,
                        "[ASM-Lite] Injected attached-vendorize failure after descriptor references were retargeted to the staged mirror.",
                        mirrorResult.TargetPath,
                        "Disable the descriptor-retarget failure injection after validating rollback behavior.",
                        ASMLiteLifecycleTransactionStage.Execute,
                        discoveredParamCount,
                        diagnostic: null,
                        mirrorDetail: descriptorResult),
                        component,
                        avatar);
                }

                var liveRetargetResult = ASMLiteFullControllerWiring.TryRetargetLiveFullControllerGeneratedAssetsWithDiagnostics(component, mirrorResult.TargetPath, "Vendorize Transaction Live Retarget");
                if (!liveRetargetResult.Success)
                {
                    return Complete(
                        packageOutputSnapshot,
                        FailAttachedVendorizeAndRollback(
                        component,
                        avatar,
                        beforeState,
                        originalComponentState,
                        mirrorResult,
                        liveRetargetResult.Message,
                        liveRetargetResult.ContextPath,
                        liveRetargetResult.Remediation,
                        ASMLiteLifecycleTransactionStage.Execute,
                        discoveredParamCount,
                        diagnostic: liveRetargetResult),
                        component,
                        avatar);
                }

                if (ShouldFailForTesting(ASMLiteLifecycleTransactionTestFailurePoint.AfterLiveFullControllerRetarget))
                {
                    return Complete(
                        packageOutputSnapshot,
                        FailAttachedVendorizeAndRollback(
                        component,
                        avatar,
                        beforeState,
                        originalComponentState,
                        mirrorResult,
                        "[ASM-Lite] Injected attached-vendorize failure after live FullController references were retargeted to vendorized assets.",
                        mirrorResult.TargetPath,
                        "Disable the live-FullController failure injection after validating rollback behavior.",
                        ASMLiteLifecycleTransactionStage.Execute,
                        discoveredParamCount,
                        diagnostic: null),
                        component,
                        avatar);
                }

                ApplyComponentVendorizedState(component, useVendorizedGeneratedAssets: true, vendorizedGeneratedAssetsPath: mirrorResult.TargetPath);
                var afterMutationState = ResolveToolState(avatar, component);
                string verifyFailureMessage = string.Empty;
                string verifyFailureContext = string.Empty;
                if (ShouldFailForTesting(ASMLiteLifecycleTransactionTestFailurePoint.DuringVendorizeVerify)
                    || !ASMLiteLifecycleVerification.VerifyAttachedVendorizeState(component, avatar, mirrorResult.TargetPath, out verifyFailureMessage, out verifyFailureContext))
                {
                    return Complete(
                        packageOutputSnapshot,
                        FailAttachedVendorizeAndRollback(
                        component,
                        avatar,
                        beforeState,
                        originalComponentState,
                        mirrorResult,
                        ShouldFailForTesting(ASMLiteLifecycleTransactionTestFailurePoint.DuringVendorizeVerify)
                            ? "[ASM-Lite] Injected attached-vendorize verification failure after component state switched to vendorized mode."
                            : verifyFailureMessage,
                        ShouldFailForTesting(ASMLiteLifecycleTransactionTestFailurePoint.DuringVendorizeVerify)
                            ? mirrorResult.TargetPath
                            : verifyFailureContext,
                        ShouldFailForTesting(ASMLiteLifecycleTransactionTestFailurePoint.DuringVendorizeVerify)
                            ? "Disable the vendorize verification failure injection after validating rollback behavior."
                            : "Re-run attached vendorize after fixing the failing verification surface.",
                        ASMLiteLifecycleTransactionStage.Verify,
                        discoveredParamCount,
                        diagnostic: null,
                        expectedAfterFailureState: afterMutationState),
                        component,
                        avatar);
                }

                // Preserve the pre-finalize failure seam without retiring the delivery backup.
                ASMLiteGeneratedAssetMirrorService.ThrowBeforeFinalizeForTesting(mirrorResult.TargetPath);

                return Complete(
                    packageOutputSnapshot,
                    ASMLiteLifecycleTransactionResult.Pass(
                        operation: ASMLiteLifecycleOperation.AttachedVendorize,
                        beforeState: beforeState,
                        afterState: ResolveToolState(avatar, component),
                        discoveredParamCount: discoveredParamCount,
                        message: $"[ASM-Lite] Attached vendorize transaction completed successfully for '{avatar.gameObject.name}'.",
                        mirrorResult: mirrorResult),
                    component,
                    avatar);
            }
            catch (Exception ex)
            {
                ASMLiteLifecycleTransactionResult failure;
                try
                {
                    failure = FailAttachedVendorizeAndRollback(
                        component, avatar, beforeState, originalComponentState,
                        mirrorResult != null && mirrorResult.Success ? mirrorResult : null,
                        "[ASM-Lite] Attached vendorize transaction threw an exception: " + ex.Message,
                        ex.GetType().Name, "Restore the attached state before retrying vendorize.",
                        ASMLiteLifecycleTransactionStage.Execute, discoveredParamCount, diagnostic: null);
                }
                catch (Exception rollbackException)
                {
                    failure = ASMLiteLifecycleTransactionResult.Fail(
                        ASMLiteLifecycleOperation.AttachedVendorize, ASMLiteLifecycleTransactionStage.Rollback,
                        beforeState, ResolveToolState(avatar, component), ResolveToolState(avatar, component),
                        rollbackAttempted: true, rollbackSucceeded: false,
                        contextPath: mirrorResult?.BackupPath ?? ASMLiteAssetPaths.GeneratedDir,
                        remediation: "Restore retained recovery assets before retrying. " + rollbackException.Message,
                        message: "[ASM-Lite] Attached vendorize failed and rollback threw: " + ex.Message,
                        mirrorResult: mirrorResult, discoveredParamCount: discoveredParamCount);
                }
                return Complete(packageOutputSnapshot, failure, component, avatar);
            }
        }

        private static ASMLiteLifecycleTransactionResult CompleteAttachedVendorizeWithPackageOutputRestore(
            ASMLitePackageGeneratedOutputSnapshot packageOutputSnapshot,
            ASMLiteLifecycleTransactionResult result,
            ASMLiteComponent component,
            VRCAvatarDescriptor avatar)
        {
            try
            {
                packageOutputSnapshot?.Restore();
                return result;
            }
            catch (Exception ex)
            {
                string contextPath = ASMLiteAssetPaths.GeneratedDir + "; " + ASMLiteAssetPaths.GeneratedDir + ".meta; "
                    + ASMLiteAssetPaths.Prefab + "; " + ASMLiteAssetPaths.Prefab + ".meta";
                string remediation = "Restore the package generated output templates before retrying: git restore -- "
                    + ASMLiteAssetPaths.GeneratedDir + " " + ASMLiteAssetPaths.Prefab + ". " + ex.Message;
                string message = "[ASM-Lite] Lifecycle transaction failed while restoring package generated output templates.";
                ASMLiteBuildDiagnosticResult innerDiagnostic = result != null && result.Diagnostic != null && !result.Diagnostic.Success
                    ? result.Diagnostic
                    : null;
                ASMLiteBuildDiagnosticResult restoreDiagnostic = ASMLiteBuildDiagnosticResult.Fail(
                    code: "ASMLITE_PACKAGE_OUTPUT_RESTORE_FAILED",
                    contextPath: contextPath,
                    remediation: remediation,
                    message: message,
                    innerDiagnostic: innerDiagnostic);

                return ASMLiteLifecycleTransactionResult.Fail(
                    operation: result != null ? result.Operation : ASMLiteLifecycleOperation.AttachedVendorize,
                    failedStage: ASMLiteLifecycleTransactionStage.Execute,
                    beforeState: result != null ? result.BeforeState : ResolveToolState(avatar, component),
                    afterState: ResolveToolState(avatar, component),
                    rollbackState: result != null && !result.Success ? result.RollbackState : ResolveToolState(avatar, component),
                    rollbackAttempted: result != null && result.RollbackAttempted,
                    rollbackSucceeded: false,
                    contextPath: contextPath,
                    remediation: remediation,
                    message: message,
                    diagnostic: restoreDiagnostic,
                    mirrorResult: result?.MirrorResult,
                    discoveredParamCount: result != null ? result.DiscoveredParamCount : -1,
                    recoveredState: result?.RecoveredState);
            }
        }

        private static ASMLiteLifecycleTransactionResult FailAttachedVendorizeAndRollback(
            ASMLiteComponent component,
            VRCAvatarDescriptor avatar,
            ASMLiteInstallationState beforeState,
            ComponentVendorizedStateSnapshot originalComponentState,
            ASMLiteGeneratedAssetMirrorResult mirrorResult,
            string message,
            string contextPath,
            string remediation,
            ASMLiteLifecycleTransactionStage failedStage,
            int discoveredParamCount,
            ASMLiteBuildDiagnosticResult diagnostic,
            ASMLiteGeneratedAssetMirrorResult mirrorDetail = null,
            ASMLiteInstallationState? expectedAfterFailureState = null)
        {
            var afterFailureState = expectedAfterFailureState ?? ResolveToolState(avatar, component);
            bool rollbackAttempted = true;

            var restoreDescriptorResult = ASMLiteGeneratedAssetMirrorService.RestoreAvatarGeneratedAssetsToPackageManaged(avatar, mirrorResult?.TargetPath ?? string.Empty);
            var restoreLiveResult = ASMLiteFullControllerWiring.TryRetargetLiveFullControllerGeneratedAssetsWithDiagnostics(component, ASMLiteAssetPaths.ResolveGeneratedDirectory(component), "Vendorize Transaction Rollback Live Retarget");
            ApplyComponentVendorizedState(component, originalComponentState.UseVendorizedGeneratedAssets, originalComponentState.VendorizedGeneratedAssetsPath);
            var rollbackMirrorResult = mirrorResult != null
                ? ASMLiteGeneratedAssetMirrorService.RollbackVendorizedMirror(mirrorResult)
                : null;

            bool rollbackSucceeded = restoreDescriptorResult.Success
                && restoreLiveResult.Success
                && (rollbackMirrorResult == null || rollbackMirrorResult.Success)
                && ASMLiteLifecycleVerification.VerifyPackageManagedRollbackState(component, avatar, out _, out _);
            var rollbackState = ResolveToolState(avatar, component);

            return ASMLiteLifecycleTransactionResult.Fail(
                operation: ASMLiteLifecycleOperation.AttachedVendorize,
                failedStage: failedStage,
                beforeState: beforeState,
                afterState: afterFailureState,
                rollbackState: rollbackState,
                rollbackAttempted: rollbackAttempted,
                rollbackSucceeded: rollbackSucceeded,
                contextPath: contextPath,
                remediation: remediation,
                message: message,
                diagnostic: BuildRollbackDiagnostic(diagnostic, restoreLiveResult, rollbackSucceeded),
                mirrorResult: mirrorDetail ?? rollbackMirrorResult ?? mirrorResult,
                discoveredParamCount: discoveredParamCount);
        }
    }
}
