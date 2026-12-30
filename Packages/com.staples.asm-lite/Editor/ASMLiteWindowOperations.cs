using ASMLite;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace ASMLite.Editor
{
    /// <summary>
    /// Durable backend actions used by <see cref="ASMLiteWindow"/>.
    /// Keeps lifecycle, mirror, build, and FullController policy out of the EditorWindow adapter.
    /// </summary>
    internal static class ASMLiteWindowOperations
    {
        public static bool IsGeneratedPresetsMenu(VRCExpressionsMenu menu)
        {
            if (menu == null)
                return false;

            return ASMLiteGeneratedOwnershipPolicy.IsGeneratedPresetsMenuFileName(AssetDatabase.GetAssetPath(menu));
        }

        public static bool IsGeneratedMenuAsset(VRCExpressionsMenu menu)
        {
            if (menu == null)
                return false;

            return ASMLiteGeneratedOwnershipPolicy.IsGeneratedMenuAssetPath(AssetDatabase.GetAssetPath(menu));
        }

        public static ASMLiteInstallationState GetAsmLiteToolState(VRCAvatarDescriptor avatar, ASMLiteComponent component)
        {
            return ASMLiteInstallationStateService.Resolve(avatar, component);
        }

        public static void CreatePrefab()
        {
            // Ordinary avatar installation consumes the shipped template read-only.
            if (AssetDatabase.LoadAssetAtPath<GameObject>(ASMLiteAssetPaths.Prefab) == null)
                Debug.LogError("[ASM-Lite] Prefab template is missing. Restore the package before adding ASM-Lite.");
        }

        public static bool HasStalePrmsEntry(GameObject instance)
        {
            return ASMLitePrefabCreator.HasStalePrmsEntry(instance);
        }

        public static bool TryRefreshLiveFullControllerWiring(GameObject instance, ASMLiteComponent component, string contextLabel)
        {
            return ASMLiteFullControllerWiring.TryRefreshLiveFullControllerWiring(instance, component, contextLabel);
        }

        public static bool TryRefreshLiveInstallPathPrefix(ASMLiteComponent component, string contextLabel)
        {
            return ASMLiteLifecycleTransactionService.TryRefreshLiveInstallPathPrefix(component, contextLabel);
        }


        public static bool TryRetargetLiveFullControllerGeneratedAssets(ASMLiteComponent component, string generatedDir)
        {
            return ASMLiteLifecycleTransactionService.TryRetargetLiveFullControllerGeneratedAssets(component, generatedDir);
        }

        public static ASMLiteRebuildResult ExecuteRebuild(
            ASMLiteComponent component,
            VRCAvatarDescriptor avatar,
            bool stagePackageManagedGeneratedAssets = true)
        {
            return ASMLiteLifecycleTransactionService.ExecuteRebuild(component, avatar, stagePackageManagedGeneratedAssets);
        }

        public static bool TryReturnAttachedVendorizedToPackageManaged(ASMLiteComponent component, VRCAvatarDescriptor avatar)
        {
            var result = ExecuteAttachedReturnToPackageManaged(component, avatar);
            if (!result.Success)
                Debug.LogError(result.ToLogString());

            return result.Success;
        }

        public static ASMLiteLifecycleTransactionResult ExecuteAttachedReturnToPackageManaged(ASMLiteComponent component, VRCAvatarDescriptor avatar)
        {
            return ASMLiteLifecycleTransactionService.ExecuteAttachedReturnToPackageManaged(component, avatar);
        }

        public static ASMLiteLifecycleTransactionResult ExecuteAttachedVendorize(ASMLiteComponent component, VRCAvatarDescriptor avatar)
        {
            return ASMLiteLifecycleTransactionService.ExecuteAttachedVendorize(component, avatar);
        }

        public static ASMLiteLifecycleTransactionResult ExecuteVendorizeAndDetach(ASMLiteComponent component, VRCAvatarDescriptor avatar)
        {
            return ASMLiteLifecycleTransactionService.ExecuteVendorizeAndDetach(component, avatar);
        }

        public static ASMLiteLifecycleTransactionResult ExecuteDetachToDirectDelivery(ASMLiteComponent component, VRCAvatarDescriptor avatar)
        {
            return ASMLiteLifecycleTransactionService.ExecuteDetachToDirectDelivery(component, avatar);
        }

        internal static bool TryDetachInstallation(ASMLiteComponent component, bool vendorizeToAssets,
            out ASMLiteMigrationContinuityService.ComponentCustomizationSnapshot customization, out string detail)
        {
            customization = default;
            if (!ASMLiteInstallationOwnership.TryPlan(component, forDetach: true, out var installation, out detail))
                return false;

            var result = vendorizeToAssets
                ? ExecuteVendorizeAndDetach(component, installation.Avatar)
                : ExecuteDetachToDirectDelivery(component, installation.Avatar);
            if (!result.Success)
            {
                detail = result.ToLogString();
                return false;
            }

            customization = ASMLiteMigrationContinuityService.CaptureCustomizationSnapshot(component);
            // A build can create or localize the live FullController and refresh its routing.
            if (!ASMLiteInstallationOwnership.TryPlan(component, forDetach: true, out installation, out detail))
            {
                detail = $"[ASM-Lite] The avatar data was baked, but the editable installation was not removed. {detail}";
                return false;
            }

            if (!installation.TryRemove(vendorizeToAssets ? "Vendorize + Detach" : "Detach ASM-Lite"))
            {
                detail = "[ASM-Lite] The avatar data was baked, but Unity could not remove the editable installation.";
                return false;
            }

            detail = result.Message;
            return true;
        }

        internal static bool TryRemoveInstallation(ASMLiteComponent component, out string detail)
        {
            if (!ASMLiteInstallationOwnership.TryPlan(component, forDetach: false, out var installation, out detail))
                return false;

            if (!installation.TryRemove("Remove ASM-Lite Prefab"))
            {
                detail = "[ASM-Lite] Unity could not remove the editable installation.";
                return false;
            }

            var cleanup = ASMLiteBuilder.CleanUpAvatarAssetsWithReport(installation.Avatar);
            detail = $"[ASM-Lite] Installation removed from avatar. removedRoutingHelpers={installation.RoutingHelperCount}, cleanupFxLayers={cleanup.FxLayersRemoved}, cleanupFxParams={cleanup.FxParamsRemoved}, cleanupExprParams={cleanup.ExprParamsRemoved}, cleanupMenuControls={cleanup.MenuControlsRemoved}.";
            return true;
        }

        public static ASMLiteLifecycleTransactionResult ExecuteDetachedReturnToPackageManagedRecovery(
            VRCAvatarDescriptor avatar,
            ASMLiteMigrationContinuityService.ComponentCustomizationSnapshot pendingSnapshot)
        {
            return ASMLiteLifecycleTransactionService.ExecuteDetachedReturnToPackageManagedRecovery(avatar, pendingSnapshot);
        }

    }
}
