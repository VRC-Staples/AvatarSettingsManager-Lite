using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace ASMLite.Editor
{
    internal static class ASMLiteLifecycleVerification
    {
        internal static bool VerifyAttachedVendorizeState(
            ASMLiteComponent component,
            VRCAvatarDescriptor avatar,
            string vendorizedDir,
            out string failureMessage,
            out string failureContext)
        {
            if (!VerifyComponentVendorizedState(component, expectedUseVendorized: true, expectedPath: vendorizedDir, out failureMessage, out failureContext))
                return false;

            if (!VerifyLiveFullControllerReferencesUnderPrefix(component, vendorizedDir, out failureMessage, out failureContext))
                return false;

            if (!AssetDatabase.IsValidFolder(vendorizedDir))
            {
                failureMessage = "[ASM-Lite] Attached vendorize verification failed because the vendorized generated-assets folder was missing.";
                failureContext = vendorizedDir;
                return false;
            }

            if (HasAvatarGeneratedReferencesUnderPrefix(avatar, ASMLiteAssetPaths.GeneratedDir))
            {
                failureMessage = "[ASM-Lite] Attached vendorize verification failed because descriptor-level generated assets still referenced package-managed generated assets after vendorization.";
                failureContext = ASMLiteAssetPaths.GeneratedDir;
                return false;
            }

            if (ResolveToolState(avatar, component) != ASMLiteInstallationState.Vendorized)
            {
                failureMessage = "[ASM-Lite] Attached vendorize verification failed because tool-state classification did not resolve to Vendorized.";
                failureContext = "toolState";
                return false;
            }

            failureMessage = string.Empty;
            failureContext = string.Empty;
            return true;
        }

        internal static bool VerifyAttachedReturnState(
            ASMLiteComponent component,
            VRCAvatarDescriptor avatar,
            string vendorizedDir,
            out string failureMessage,
            out string failureContext)
        {
            if (!VerifyComponentVendorizedState(component, expectedUseVendorized: false, expectedPath: string.Empty, out failureMessage, out failureContext))
                return false;

            if (!VerifyLiveFullControllerReferencesUnderPrefix(component, ASMLiteAssetPaths.ResolveGeneratedDirectory(component), out failureMessage, out failureContext))
                return false;

            if (AssetDatabase.IsValidFolder(vendorizedDir))
            {
                failureMessage = "[ASM-Lite] Attached return verification failed because the vendorized generated-assets folder still existed after delete staging.";
                failureContext = vendorizedDir;
                return false;
            }

            if (HasAvatarGeneratedReferencesUnderPrefix(avatar, vendorizedDir))
            {
                failureMessage = "[ASM-Lite] Attached return verification failed because descriptor-level generated assets still referenced the vendorized folder.";
                failureContext = vendorizedDir;
                return false;
            }

            if (ResolveToolState(avatar, component) != ASMLiteInstallationState.PackageManaged)
            {
                failureMessage = "[ASM-Lite] Attached return verification failed because tool-state classification did not resolve to PackageManaged.";
                failureContext = "toolState";
                return false;
            }

            failureMessage = string.Empty;
            failureContext = string.Empty;
            return true;
        }

        internal static bool VerifyPackageManagedRollbackState(
            ASMLiteComponent component,
            VRCAvatarDescriptor avatar,
            out string failureMessage,
            out string failureContext)
        {
            return VerifyAttachedReturnState(component, avatar, NormalizeOptionalPath(component != null ? component.vendorizedGeneratedAssetsPath : string.Empty), out failureMessage, out failureContext)
                && ResolveToolState(avatar, component) == ASMLiteInstallationState.PackageManaged;
        }

        internal static bool VerifyGeneratedAssetBackupsUnreferenced(
            VRCAvatarDescriptor avatar,
            out string failureMessage,
            out string failureContext,
            params ASMLiteGeneratedAssetMirrorResult[] pendingGraphs)
        {
            foreach (var inspection in InspectGeneratedAssetBackups(avatar, forDeletion: false, pendingGraphs))
            {
                if (inspection.FailureMessage == null)
                    continue;
                failureMessage = inspection.FailureMessage;
                failureContext = inspection.FailureContext;
                return false;
            }
            failureMessage = failureContext = string.Empty;
            return true;
        }

        internal static ASMLiteGeneratedAssetBackupRetirement.Inspection[] InspectGeneratedAssetBackups(
            VRCAvatarDescriptor avatar,
            bool forDeletion,
            params ASMLiteGeneratedAssetMirrorResult[] pendingGraphs) =>
            ASMLiteGeneratedAssetBackupRetirement.Inspect(avatar, forDeletion, HasAvatarGeneratedReferencesUnderPrefix, pendingGraphs);

        internal static bool VerifyDirectDeliveryState(
            ASMLiteComponent component,
            VRCAvatarDescriptor avatar,
            ASMLiteInstallationState expectedDetachedState,
            string vendorizedDir,
            out string failureMessage,
            out string failureContext)
        {
            if (avatar == null)
            {
                failureMessage = "[ASM-Lite] Detach verification failed because the avatar descriptor was missing.";
                failureContext = "avatar";
                return false;
            }

            string generatedDir = expectedDetachedState == ASMLiteInstallationState.Vendorized
                ? NormalizeOptionalPath(vendorizedDir) : ASMLiteAssetPaths.ResolveGeneratedDirectory(component);
            var presets = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(generatedDir + "/" + ASMLiteGeneratedOwnershipPolicy.PresetsMenuFileName);
            var fx = avatar.baseAnimationLayers?
                .FirstOrDefault(layer => layer.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController as AnimatorController;
            bool menuDelivered = component != null && presets?.controls != null && presets.controls.Count == component.slotCount
                && presets.controls.All(control => control?.type == VRCExpressionsMenu.Control.ControlType.SubMenu && control.subMenu != null)
                && avatar.expressionsMenu?.controls != null
                && avatar.expressionsMenu.controls.Any(control => control?.type == VRCExpressionsMenu.Control.ControlType.SubMenu && control.subMenu == presets);
            bool parametersDelivered = ASMLiteBuilder.VerifyDirectParameters(component, avatar, fx, generatedDir);
            bool fxDelivered = fx != null && avatar.baseAnimationLayers.Any(layer =>
                layer.type == VRCAvatarDescriptor.AnimLayerType.FX && !layer.isDefault && layer.animatorController == fx);
            if (!menuDelivered || !parametersDelivered || !fxDelivered)
            {
                failureMessage = $"[ASM-Lite] Detach verification failed because required direct-delivery content was missing (menu: {menuDelivered}, parameters: {parametersDelivered}, FX: {fxDelivered}).";
                failureContext = avatar.gameObject.name;
                return false;
            }

            if (expectedDetachedState == ASMLiteInstallationState.Vendorized)
            {
                string normalizedVendorizedDir = NormalizeOptionalPath(vendorizedDir);
                if (string.IsNullOrWhiteSpace(normalizedVendorizedDir) || !AssetDatabase.IsValidFolder(normalizedVendorizedDir))
                {
                    failureMessage = "[ASM-Lite] Vendorize + detach verification failed because the vendorized generated-assets folder was missing.";
                    failureContext = normalizedVendorizedDir;
                    return false;
                }

                if (!HasAvatarGeneratedReferencesUnderPrefix(avatar, normalizedVendorizedDir))
                {
                    failureMessage = "[ASM-Lite] Vendorize + detach verification failed because descriptor-level generated assets were not routed through the vendorized folder after direct delivery.";
                    failureContext = normalizedVendorizedDir;
                    return false;
                }
            }

            var detachedState = ASMLiteInstallationStateService.Resolve(avatar, null);
            if (detachedState != expectedDetachedState)
            {
                failureMessage = $"[ASM-Lite] Detach verification failed because tool-state classification did not resolve to {expectedDetachedState} after direct delivery.";
                failureContext = "toolState";
                return false;
            }

            failureMessage = string.Empty;
            failureContext = string.Empty;
            return true;
        }

        internal static bool VerifyAttachedStateAfterDetachRollback(
            ASMLiteComponent component,
            VRCAvatarDescriptor avatar,
            ASMLiteInstallationState beforeState,
            string expectedPath,
            ASMLiteInstallationState detachedBaselineState,
            out string failureMessage,
            out string failureContext)
        {
            bool vendorized = beforeState == ASMLiteInstallationState.Vendorized;
            if (!VerifyComponentVendorizedState(component, vendorized, expectedPath, out failureMessage, out failureContext))
                return false;

            if (ASMLiteInstallationStateService.Resolve(avatar, null) != detachedBaselineState)
            {
                failureMessage = "[ASM-Lite] Detach rollback failed because the descriptor did not recover its original runtime-marker state.";
                failureContext = "toolState";
                return false;
            }

            failureMessage = string.Empty;
            failureContext = string.Empty;
            return true;
        }

        internal static bool VerifyDetachedRecoveryState(
            ASMLiteComponent component,
            VRCAvatarDescriptor avatar,
            out string failureMessage,
            out string failureContext)
        {
            if (!VerifyComponentVendorizedState(component, expectedUseVendorized: false, expectedPath: string.Empty, out failureMessage, out failureContext))
                return false;

            if (!VerifyLiveFullControllerReferencesUnderPrefix(component, ASMLiteAssetPaths.ResolveGeneratedDirectory(component), out failureMessage, out failureContext))
                return false;

            if (ResolveToolState(avatar, component) != ASMLiteInstallationState.PackageManaged)
            {
                failureMessage = "[ASM-Lite] Detached recovery verification failed because the reattached avatar did not resolve to PackageManaged tool state.";
                failureContext = "toolState";
                return false;
            }

            failureMessage = string.Empty;
            failureContext = string.Empty;
            return true;
        }

        private static bool VerifyComponentVendorizedState(
            ASMLiteComponent component,
            bool expectedUseVendorized,
            string expectedPath,
            out string failureMessage,
            out string failureContext)
        {
            if (component == null)
            {
                failureMessage = "[ASM-Lite] Lifecycle transaction verification failed because the ASM-Lite component was missing.";
                failureContext = "component";
                return false;
            }

            string normalizedExpectedPath = NormalizeOptionalPath(expectedPath);
            string normalizedActualPath = NormalizeOptionalPath(component.vendorizedGeneratedAssetsPath);
            if (component.useVendorizedGeneratedAssets != expectedUseVendorized)
            {
                failureMessage = "[ASM-Lite] Lifecycle transaction verification failed because the component vendorized-mode flag did not match the expected state.";
                failureContext = component.gameObject.name;
                return false;
            }

            if (!string.Equals(normalizedActualPath, normalizedExpectedPath, StringComparison.Ordinal))
            {
                failureMessage = "[ASM-Lite] Lifecycle transaction verification failed because the component vendorized generated-assets path did not match the expected state.";
                failureContext = normalizedActualPath;
                return false;
            }

            failureMessage = string.Empty;
            failureContext = string.Empty;
            return true;
        }

        private static bool VerifyLiveFullControllerReferencesUnderPrefix(
            ASMLiteComponent component,
            string expectedPrefix,
            out string failureMessage,
            out string failureContext)
        {
            var snapshotResult = ASMLiteFullControllerWiring.TryCaptureLiveFullControllerReferenceSnapshot(component, "Lifecycle Transaction Verify", out var snapshot);
            if (!snapshotResult.Success)
            {
                failureMessage = snapshotResult.Message;
                failureContext = snapshotResult.ContextPath;
                return false;
            }

            string normalizedExpectedPrefix = NormalizeOptionalPath(expectedPrefix);
            if (snapshot.ControllersArraySize == 0 || snapshot.MenusArraySize == 0
                || !ASMLiteGeneratedOwnershipPolicy.PathStartsWith(snapshot.ControllerAssetPath, normalizedExpectedPrefix)
                || !ASMLiteGeneratedOwnershipPolicy.PathStartsWith(snapshot.MenuAssetPath, normalizedExpectedPrefix)
                || !ASMLiteGeneratedOwnershipPolicy.PathStartsWith(snapshot.ParametersAssetPath, normalizedExpectedPrefix))
            {
                failureMessage = "[ASM-Lite] Lifecycle transaction verification failed because live FullController references were not retargeted to the expected generated-assets prefix.";
                failureContext = normalizedExpectedPrefix;
                return false;
            }

            failureMessage = string.Empty;
            failureContext = string.Empty;
            return true;
        }

        private static bool HasAvatarGeneratedReferencesUnderPrefix(VRCAvatarDescriptor avatar, string prefix)
        {
            if (avatar == null || string.IsNullOrEmpty(prefix))
                return false;

            return ASMLiteGeneratedOwnershipPolicy.HasDescriptorGeneratedReferencesUnderPrefix(avatar, prefix)
                || (avatar.specialAnimationLayers != null && avatar.specialAnimationLayers.Any(layer =>
                    layer.animatorController != null
                    && ASMLiteGeneratedOwnershipPolicy.PathStartsWith(AssetDatabase.GetAssetPath(layer.animatorController), prefix)));
        }

        private static ASMLiteInstallationState ResolveToolState(VRCAvatarDescriptor avatar, ASMLiteComponent component)
        {
            return ASMLiteInstallationStateService.Resolve(avatar, component);
        }

        private static string NormalizeOptionalPath(string path)
        {
            return string.IsNullOrWhiteSpace(path)
                ? string.Empty
                : path.Replace('\\', '/').TrimEnd('/');
        }
    }
}
