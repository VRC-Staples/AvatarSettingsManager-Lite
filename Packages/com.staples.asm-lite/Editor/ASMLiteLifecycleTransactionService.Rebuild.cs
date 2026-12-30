using System;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace ASMLite.Editor
{
    internal static partial class ASMLiteLifecycleTransactionService
    {
        internal static ASMLiteRebuildResult ExecuteRebuild(
            ASMLiteComponent component,
            VRCAvatarDescriptor avatar,
            bool stagePackageManagedGeneratedAssets = true)
        {
            int discoveredParamCount = -1;
            ASMLiteBuilder.RebuildMigrationReport migrationReport = default;
            if (component == null)
                return new ASMLiteRebuildResult(false, discoveredParamCount, migrationReport);

            try
            {
                var rebuildAvatar = ResolveRebuildAvatar(component, avatar);
                var budget = ASMLiteBuilder.CalculateParameterBudget(rebuildAvatar,
                    ASMLiteMigrationContinuityService.CaptureCustomizationSnapshot(component)).ToDiagnostic();
                if (!budget.Success)
                {
                    Debug.LogError(budget.ToLogString());
                    return new ASMLiteRebuildResult(false, discoveredParamCount, migrationReport);
                }
                bool wasUsingVendorizedGeneratedAssets = component.useVendorizedGeneratedAssets;
                var originalComponentState = CaptureComponentVendorizedState(component);
                bool shouldIsolateGeneratedOutputs = wasUsingVendorizedGeneratedAssets || stagePackageManagedGeneratedAssets;
                if (stagePackageManagedGeneratedAssets
                    && !wasUsingVendorizedGeneratedAssets
                    && !TryValidatePackageManagedRebuildAvatar(rebuildAvatar, out string packageManagedValidationFailure))
                {
                    Debug.LogWarning("[ASM-Lite] Package-managed rebuild aborted because avatar descriptor generated-asset references could not be safely retargeted. " + packageManagedValidationFailure);
                    return new ASMLiteRebuildResult(false, discoveredParamCount, migrationReport);
                }

                ASMLitePackageGeneratedOutputSnapshot packageOutputSnapshot = shouldIsolateGeneratedOutputs
                    ? ASMLitePackageGeneratedOutputSnapshot.Capture()
                    : null;
                using var descriptorRollback = ASMLiteDirectDeliveryRollbackSnapshot.Capture(rebuildAvatar);
                using var routing = new ASMLiteBuilder.RoutingTransaction(component);
                ASMLiteGeneratedAssetMirrorResult retainedWorkingGraph = null;
                ASMLiteGeneratedAssetMirrorResult stagedMirror = null;
                var initialReferenceCapture = ASMLiteFullControllerWiring.TryCaptureLiveFullControllerReferenceSnapshot(
                    component, "Rebuild rollback baseline", out var initialReferences);
                var rebuildSource = initialReferenceCapture.Success && wasUsingVendorizedGeneratedAssets
                    ? ASMLiteGeneratedAssetMirrorService.ResolveRebuildSource(component, initialReferences) : null;
                // Routing can localize the prefab component and discard stale RID overrides.
                string priorParameters = rebuildSource.HasValue
                    ? ASMLiteGeneratedAssetMirrorService.ResolvePriorParameters(component, ASMLiteAssetPaths.ResolveGeneratedDirectory(component))
                    : null;
                ASMLiteFullControllerReferenceSnapshot previousWorkingReferences = default;
                bool rebuildCompleted = false;
                bool rebuildAbortedBeforeBuild = false;
                Exception rebuildException = null;
                Exception packageOutputRestoreException = null;
                try
                {
                    // Cleanup/build may mutate descriptor assets. Keep the previous mirror
                    // untouched until staging has secured its rollback copy.
                    if (wasUsingVendorizedGeneratedAssets)
                    {
                        var detachResult = ASMLiteGeneratedAssetMirrorService.RestoreAvatarGeneratedAssetsToPackageManaged(
                            rebuildAvatar, component.vendorizedGeneratedAssetsPath);
                        if (!detachResult.Success)
                            throw new InvalidOperationException(detachResult.ToLogString());
                    }

                    // Rebuild-prep contract for the reverted VF delivery path:
                    // 1) collapse duplicate stale VF.Model.VRCFury components, preserving one;
                    // 2) strip only direct-injection-era descriptor remnants (ASMLite_ namespace)
                    //    so rebuild input reflects generated assets + VF wiring only.
                    migrationReport = ASMLiteBuilder.PrepareRevertedDeliveryRebuild(component);

                    if (!TryRefreshLiveInstallPathPrefix(component, "Bake", routing))
                    {
                        Debug.LogError("[ASM-Lite] Bake aborted before asset rebuild because live FullController menu prefix refresh failed.");
                        rebuildAbortedBeforeBuild = true;
                    }
                    else
                    {
                        var buildResult = ASMLiteGeneratedAssetBuildTransaction.Execute(component,
                            shouldIsolateGeneratedOutputs ? (Action<ASMLiteGeneratedAssetMirrorResult, ASMLiteFullControllerReferenceSnapshot>)((graph, references) =>
                            {
                                retainedWorkingGraph = graph;
                                previousWorkingReferences = initialReferenceCapture.Success ? initialReferences : references;
                            }) : null, deferRouting: true, priorParameters: priorParameters);
                        if (!buildResult.Success)
                        {
                            Debug.LogError(buildResult.Diagnostic.ToLogString());
                        }
                        else
                        {
                            discoveredParamCount = buildResult.DiscoveredParamCount;

                            if (!shouldIsolateGeneratedOutputs)
                            {
                                rebuildCompleted = true;
                            }
                            else
                            {
                                if (TryStageRebuildGeneratedAssetsToAvatarLocal(
                                    component,
                                    rebuildAvatar,
                                    rebuildSource,
                                    out stagedMirror))
                                {
                                    // Exercise the existing pre-finalize seam without releasing either backup.
                                    ASMLiteGeneratedAssetMirrorService.ThrowBeforeFinalizeForTesting(stagedMirror.TargetPath);
                                    ApplyComponentVendorizedState(component, true, stagedMirror.TargetPath);
                                    if (!ASMLiteLifecycleVerification.VerifyAttachedVendorizeState(component, rebuildAvatar,
                                        stagedMirror.TargetPath, out string message, out string context))
                                        throw new InvalidOperationException(message + " Context: '" + context + "'.");
                                    rebuildCompleted = true;
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    rebuildException = ex;
                }
                finally
                {
                    if (packageOutputSnapshot != null)
                    {
                        try
                        {
                            packageOutputSnapshot.Restore();
                        }
                        catch (Exception ex)
                        {
                            packageOutputRestoreException = ex;
                        }
                    }
                }

                if (rebuildCompleted && packageOutputRestoreException == null)
                {
                    try
                    {
                        // Reimporting protected package assets must not invalidate the selected graph.
                        if (stagedMirror != null && !ASMLiteLifecycleVerification.VerifyAttachedVendorizeState(
                            component, rebuildAvatar, stagedMirror.TargetPath, out string message, out string context))
                            throw new InvalidOperationException(message + " Context: '" + context + "'.");
                        AssetDatabase.Refresh();
                        if (stagedMirror != null && !ASMLiteLifecycleVerification.VerifyGeneratedAssetBackupsUnreferenced(
                            rebuildAvatar, out string blocked, out string backup, stagedMirror, retainedWorkingGraph))
                            throw new InvalidOperationException(blocked + " Context: '" + backup + "'.");
                    }
                    catch (Exception ex)
                    {
                        rebuildCompleted = false;
                        rebuildException = ex;
                    }
                }

                if (!rebuildCompleted || packageOutputRestoreException != null)
                {
                    rebuildCompleted = false;
                    try
                    {
                        if (stagedMirror != null && stagedMirror.Success)
                        {
                            // Unbind replacement descriptor identities before removing the replacement.
                            var descriptorRestore = ASMLiteGeneratedAssetMirrorService.RestoreAvatarGeneratedAssetsToPackageManaged(
                                rebuildAvatar, stagedMirror.TargetPath);
                            if (!descriptorRestore.Success)
                                Debug.LogError(descriptorRestore.ToLogString());
                            var mirrorRollback = ASMLiteGeneratedAssetMirrorService.RollbackVendorizedMirror(stagedMirror);
                            if (!mirrorRollback.Success)
                            {
                                Debug.LogError(mirrorRollback.ToLogString());
                                rebuildException = new InvalidOperationException(mirrorRollback.ToLogString(), rebuildException);
                            }
                        }
                        if (retainedWorkingGraph != null)
                        {
                            var graphRollback = ASMLiteGeneratedAssetMirrorService.RollbackVendorizedMirror(retainedWorkingGraph);
                            if (!graphRollback.Success)
                                rebuildException = new InvalidOperationException(graphRollback.ToLogString(), rebuildException);
                        }

                        ApplyComponentVendorizedState(component, originalComponentState.UseVendorizedGeneratedAssets,
                            originalComponentState.VendorizedGeneratedAssetsPath);
                        if (!descriptorRollback.TryRestore(rebuildAvatar, out string context, out string remediation))
                            rebuildException = new InvalidOperationException("Rebuild descriptor rollback failed at '" + context + "': " + remediation, rebuildException);
                        if (retainedWorkingGraph != null || initialReferenceCapture.Success)
                        {
                            var liveRestore = ASMLiteFullControllerWiring.TryRestoreLiveFullControllerReferenceSnapshot(
                                component, retainedWorkingGraph != null ? previousWorkingReferences : initialReferences,
                                "Rebuild working-graph rollback");
                            if (!liveRestore.Success)
                                rebuildException = new InvalidOperationException(liveRestore.ToLogString(), rebuildException);
                        }
                    }
                    catch (Exception ex)
                    {
                        rebuildException = new InvalidOperationException("Rebuild rollback threw an exception: " + ex.Message, rebuildException);
                    }
                    finally
                    {
                        // Component, descriptor and live restoration save assets. Protected bytes go last.
                        try
                        {
                            packageOutputSnapshot?.Restore();
                        }
                        catch (Exception ex)
                        {
                            packageOutputRestoreException = ex;
                        }
                    }
                }

                if (packageOutputRestoreException != null)
                {
                    string rollbackDetail = rebuildException == null ? string.Empty : " Rollback detail: " + rebuildException.Message;
                    Debug.LogError($"[ASM-Lite] Failed to restore package generated outputs after rebuild. Context: '{ASMLiteAssetPaths.GeneratedDir}; {ASMLiteAssetPaths.Prefab}'. Remediation: Restore the protected package generated outputs before rebuilding again.{rollbackDetail} {packageOutputRestoreException.Message}");
                    return new ASMLiteRebuildResult(false, discoveredParamCount, migrationReport);
                }

                if (rebuildException != null)
                {
                    return new ASMLiteRebuildResult(false, discoveredParamCount, migrationReport, rebuildException);
                }

                if (rebuildAbortedBeforeBuild || !rebuildCompleted)
                    return new ASMLiteRebuildResult(false, discoveredParamCount, migrationReport);

                routing.Commit();
                // Commit is complete. Cleanup can retain recovery material, but cannot undo this graph.
                CleanupCommittedGeneratedGraphs(rebuildAvatar, "Rebuild", stagedMirror, retainedWorkingGraph);
                if (stagedMirror != null)
                    Debug.Log(wasUsingVendorizedGeneratedAssets
                        ? $"[ASM-Lite] Vendorized payload sync complete at '{stagedMirror.TargetPath}'."
                        : $"[ASM-Lite] Package-managed rebuild staged generated assets at '{stagedMirror.TargetPath}' and restored package templates.");
                return new ASMLiteRebuildResult(true, discoveredParamCount, migrationReport);
            }
            catch (Exception ex)
            {
                return new ASMLiteRebuildResult(false, discoveredParamCount, migrationReport, ex);
            }
        }

        private static VRCAvatarDescriptor ResolveRebuildAvatar(ASMLiteComponent component, VRCAvatarDescriptor selectedAvatar)
        {
            if (selectedAvatar != null)
                return selectedAvatar;

            return component != null
                ? component.GetComponentInParent<VRCAvatarDescriptor>(includeInactive: true)
                : null;
        }

        private static bool TryValidatePackageManagedRebuildAvatar(VRCAvatarDescriptor avatar, out string failureMessage)
        {
            if (avatar == null)
            {
                failureMessage = "No VRCAvatarDescriptor was available for avatar-local generated-asset staging.";
                return false;
            }

            if (avatar.baseAnimationLayers == null)
            {
                failureMessage = "The avatar descriptor base animation layers array was null.";
                return false;
            }

            failureMessage = string.Empty;
            return true;
        }

        private static bool TryStageRebuildGeneratedAssetsToAvatarLocal(
            ASMLiteComponent component,
            VRCAvatarDescriptor avatar,
            ASMLiteFullControllerReferenceSnapshot? rebuildSource,
            out ASMLiteGeneratedAssetMirrorResult mirrorResult)
        {
            mirrorResult = null;
            if (component == null)
            {
                Debug.LogError("[ASM-Lite] Rebuild generated-asset staging failed because the ASM-Lite component was null.");
                return false;
            }

            if (avatar == null)
            {
                Debug.LogError("[ASM-Lite] Rebuild generated-asset staging failed because the avatar descriptor was null.");
                return false;
            }

            mirrorResult = ASMLiteGeneratedAssetMirrorService.StageVendorizedMirror(avatar,
                ASMLiteAssetPaths.ResolveGeneratedDirectory(component), rebuildSource: rebuildSource);
            if (!mirrorResult.Success)
            {
                Debug.LogError(mirrorResult.ToLogString());
                return false;
            }

            var descriptorResult = ASMLiteGeneratedAssetMirrorService.RetargetAvatarGeneratedAssetsToVendorized(avatar, mirrorResult.TargetPath);
            if (!descriptorResult.Success)
            {
                Debug.LogError(descriptorResult.ToLogString());
                return false;
            }

            return TryRetargetLiveFullControllerGeneratedAssets(component, mirrorResult.TargetPath);
        }
    }
}
