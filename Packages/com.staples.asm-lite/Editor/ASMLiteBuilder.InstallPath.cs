using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ASMLite;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDKBase;

namespace ASMLite.Editor
{
    public static partial class ASMLiteBuilder
    {
        private const string RoutingObjectName = "ASM-Lite Install Path Routing";

        // Route edits belong to the outer operation. A rollback must not recompute a route
        // from the user's new settings, or destroy an unrelated object found by name.
        internal sealed class RoutingTransaction : IDisposable
        {
            private readonly ASMLiteComponent component;
            private readonly string prefix;
            private GameObject created;
            private GameObject retiring;
            private UnityEngine.Object edited;
            private string source, destination;
            private bool committed;

            internal RoutingTransaction(ASMLiteComponent component)
            {
                this.component = component;
                if (!component) return;
                var live = ASMLiteFullControllerWiring.FindLiveVrcFuryComponent(component.gameObject);
                if (live == null) return;
                using var data = new SerializedObject(live);
                using var field = data.FindProperty(ASMLiteDriftProbe.MenuPrefixPath);
                if (field?.propertyType == SerializedPropertyType.String) prefix = field.stringValue;
            }

            internal void RecordEdit(SerializedObject data, string from, string to)
            {
                edited = data.targetObject;
                source = from;
                destination = to;
            }

            internal void RecordCreation(GameObject helper) => created = helper;
            internal void Retire(GameObject helper) => retiring = helper;

            internal void Commit()
            {
                if (retiring != null) UnityEngine.Object.DestroyImmediate(retiring);
                committed = true;
            }

            public void Dispose()
            {
                if (committed) return;
                if (created != null) UnityEngine.Object.DestroyImmediate(created);
                if (edited != null)
                {
                    using var data = new SerializedObject(edited);
                    if (!TryGetMoveMenuPaths(data, out var from, out var to))
                        throw new InvalidOperationException("[ASM-Lite] Cannot restore the original MoveMenu paths.");
                    from.stringValue = source;
                    to.stringValue = destination;
                    data.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(edited);
                }
                if (prefix == null || component == null) return;
                var live = ASMLiteFullControllerWiring.FindLiveVrcFuryComponent(component.gameObject);
                if (live == null) throw new InvalidOperationException("[ASM-Lite] Cannot restore the original FullController prefix.");
                using var serialized = new SerializedObject(live);
                using var field = serialized.FindProperty(ASMLiteDriftProbe.MenuPrefixPath);
                if (field?.propertyType != SerializedPropertyType.String)
                    throw new InvalidOperationException("[ASM-Lite] Cannot restore the original menu prefix field.");
                if (field.stringValue == prefix) return;
                field.stringValue = prefix;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(live);
                PrefabUtility.RecordPrefabInstancePropertyModifications(live);
            }
        }

        internal static bool IsOwnedRoutingHelper(ASMLiteComponent component, VRCAvatarDescriptor avatar, Transform helper)
        {
            if (!component || !avatar || !helper || helper.parent != avatar.transform || helper.name != RoutingObjectName) return false;
            foreach (Transform child in avatar.transform)
                if (child != helper && child.name == RoutingObjectName) return false;
            bool owned = TryReadRoute(component, avatar, helper, out var data, out _, out _);
            data?.Dispose();
            return owned;
        }

        private static bool TryReadRoute(ASMLiteComponent component, VRCAvatarDescriptor avatar, Transform helper,
            out SerializedObject routing, out SerializedProperty fromPath, out SerializedProperty toPath)
        {
            routing = null;
            fromPath = toPath = null;
            var components = helper.GetComponents<Component>();
            if (helper.childCount != 0 || components.Length != 2 || !(components[1] is MonoBehaviour feature)
                || feature.GetType() != ASMLiteFullControllerWiring.FindTypeByFullName("VF.Model.VRCFury")
                || PrefabUtility.GetCorrespondingObjectFromSource(helper) != null) return false;
            routing = new SerializedObject(feature);
            using var content = routing.FindProperty("content");
            return content?.propertyType == SerializedPropertyType.ManagedReference && content.managedReferenceValue != null
                && content.managedReferenceValue.GetType() == ASMLiteFullControllerWiring.FindTypeByFullName("VF.Model.Feature.MoveMenuItem")
                && !HasRoutingExtras(routing.FindProperty("config.features")) && !HasRoutingExtras(routing.FindProperty("features"))
                && TryGetMoveMenuPaths(routing, out fromPath, out toPath)
                && IsAsmLiteMoveMenuRoute(component, avatar, ResolveEffectiveRootControlName(component), fromPath.stringValue, toPath.stringValue);
        }

        private static ASMLiteBuildDiagnosticResult TrySyncInstallPathMoveMenuRouting(ASMLiteComponent component, RoutingTransaction transaction)
        {


            ASMLiteBuildDiagnosticResult Collision(string reason) => ASMLiteBuildDiagnosticResult.Fail(
                code: ASMLiteDiagnosticCodes.Build.InstallPrefixSyncFailed,
                contextPath: RoutingObjectName,
                remediation: "Inspect the avatar's direct children and rename unrelated objects or resolve duplicate ASM-Lite routing helpers before retrying.",
                message: $"[ASM-Lite] Install-path routing collision at '{RoutingObjectName}': {reason}");

            ASMLiteBuildDiagnosticResult UnsupportedSchema() => ASMLiteBuildDiagnosticResult.Fail(
                code: ASMLiteDiagnosticCodes.Build.InstallPrefixSyncFailed,
                contextPath: "MoveMenu routing",
                remediation: "Ensure VRCFury supports a MoveMenuItem with serialized fromPath and toPath strings.");

            var avatar = component.GetComponentInParent<VRCAvatarDescriptor>();
            if (avatar == null)
            {
                return ASMLiteBuildDiagnosticResult.Fail(
                    code: ASMLiteDiagnosticCodes.Build.InstallPrefixSyncFailed,
                    contextPath: "VRCAvatarDescriptor",
                    remediation: "Attach the ASM-Lite prefab instance under an avatar descriptor before syncing install-path routing.");
            }

            // MoveMenuItem runs at the avatar root. Inspect all direct children, including inactive ones.
            var avatarRoot = avatar.transform;
            Transform helper = null;
            for (int i = 0; i < avatarRoot.childCount; i++)
            {
                var child = avatarRoot.GetChild(i);
                if (!string.Equals(child.name, RoutingObjectName, StringComparison.Ordinal))
                    continue;
                if (helper != null)
                    return Collision("more than one direct child has the reserved name.");
                helper = child;
            }

            string installPrefix = ASMLiteFullControllerInstallPathHelper.ResolveEffectivePrefix(component);
            bool requiresRouting = !string.IsNullOrEmpty(installPrefix);
            string rootName = ResolveEffectiveRootControlName(component);
            SerializedObject routing = null;
            SerializedProperty fromPath = null;
            SerializedProperty toPath = null;
            if (helper != null && !TryReadRoute(component, avatar, helper, out routing, out fromPath, out toPath))
            {
                routing?.Dispose();
                return Collision(helper.childCount != 0 || helper.GetComponents<Component>().Length != 2
                    ? "the child is not a standalone routing helper."
                    : "the child does not contain the expected move of the ASM-Lite root menu.");
            }

            // Prepare a new helper off-avatar until its schema and the live prefix are confirmed.
            GameObject pendingHelper = null;
            try
            {
                if (helper == null && requiresRouting)
                {
                    var vfType = ASMLiteFullControllerWiring.FindTypeByFullName("VF.Model.VRCFury");
                    var moveMenuType = ASMLiteFullControllerWiring.FindTypeByFullName("VF.Model.Feature.MoveMenuItem");
                    if (vfType == null || moveMenuType == null) return UnsupportedSchema();
                    pendingHelper = new GameObject(RoutingObjectName);
                    var feature = pendingHelper.AddComponent(vfType) as MonoBehaviour;
                    if (feature == null)
                        return UnsupportedSchema();

                    routing = new SerializedObject(feature);
                    var content = routing.FindProperty("content");
                    if (content?.propertyType != SerializedPropertyType.ManagedReference)
                        return UnsupportedSchema();

                    content.managedReferenceValue = Activator.CreateInstance(moveMenuType, true);
                    if (!TryGetMoveMenuPaths(routing, out fromPath, out toPath))
                        return UnsupportedSchema();
                }

                if (!ASMLiteFullControllerWiring.TryClearLiveFullControllerMenuPrefixOverride(component))
                {
                    return ASMLiteBuildDiagnosticResult.Fail(
                        code: ASMLiteDiagnosticCodes.Build.InstallPrefixSyncFailed,
                        contextPath: ASMLiteDriftProbe.MenuPrefixPath,
                        remediation: "Ensure the live FullController menu prefix is readable and empty before using prefab-instance MoveMenu routing.",
                        message: "[ASM-Lite] Install-path sync failed: the direct FullController menu prefix could not be confirmed empty.");
                }

                if (requiresRouting)
                {
                    string destination = installPrefix + "/" + rootName;
                    if (pendingHelper != null || fromPath.stringValue != rootName || toPath.stringValue != destination)
                    {
                        if (pendingHelper == null) transaction?.RecordEdit(routing, fromPath.stringValue, toPath.stringValue);
                        fromPath.stringValue = rootName;
                        toPath.stringValue = destination;
                        routing.ApplyModifiedPropertiesWithoutUndo();
                        EditorUtility.SetDirty(routing.targetObject);
                    }

                    if (pendingHelper != null)
                    {
                        pendingHelper.transform.SetParent(avatarRoot, false);
                        transaction?.RecordCreation(pendingHelper);
                        pendingHelper = null;
                    }
                }
                else if (helper != null)
                {
                    if (transaction != null) transaction.Retire(helper.gameObject);
                    else UnityEngine.Object.DestroyImmediate(helper.gameObject);
                }

                return ASMLiteBuildDiagnosticResult.Pass();
            }
            finally
            {
                routing?.Dispose();
                if (pendingHelper != null) UnityEngine.Object.DestroyImmediate(pendingHelper);
            }
        }

        private static bool HasRoutingExtras(SerializedProperty legacyFeatures)
        {
            return legacyFeatures != null && (!legacyFeatures.isArray || legacyFeatures.arraySize != 0);
        }

        private static bool TryGetMoveMenuPaths(SerializedObject routing, out SerializedProperty fromPath, out SerializedProperty toPath)
        {
            fromPath = routing.FindProperty("content.fromPath");
            toPath = routing.FindProperty("content.toPath");
            return fromPath?.propertyType == SerializedPropertyType.String
                && toPath?.propertyType == SerializedPropertyType.String;
        }

        private static bool IsAsmLiteMoveMenuRoute(
            ASMLiteComponent component, VRCAvatarDescriptor avatar, string rootName, string source, string destination)
        {
            if (string.IsNullOrWhiteSpace(source) || string.IsNullOrEmpty(destination))
                return false;

            int prefixLength = destination.Length - source.Length - 1;
            if (prefixLength <= 0 || char.IsWhiteSpace(destination[0]) || char.IsWhiteSpace(destination[prefixLength - 1])
                || !destination.EndsWith("/" + source, StringComparison.Ordinal))
                return false;

            if (string.Equals(source, rootName, StringComparison.Ordinal))
                return true;

            // The configured root label can change before the current generated menu is rebuilt.
            bool MatchesGeneratedRoot(string assetDirectory)
            {
                var menu = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(
                    ASMLiteAssetPaths.InGeneratedDirectory(assetDirectory, ASMLiteAssetPaths.Menu));
                return menu?.controls?.Count == 1
                    && menu.controls[0]?.type == VRCExpressionsMenu.Control.ControlType.SubMenu
                    && string.Equals(menu.controls[0].name, source, StringComparison.Ordinal)
                    && AssetDatabase.GetAssetPath(menu.controls[0].subMenu) == assetDirectory + "/" + ASMLiteGeneratedOwnershipPolicy.PresetsMenuFileName;
            }

            string vendorizedDir = ASMLiteGeneratedOwnershipPolicy.NormalizeAssetPath(component.vendorizedGeneratedAssetsPath);
            return MatchesGeneratedRoot(ASMLiteAssetPaths.ResolveGeneratedDirectory(component))
                || (component.useVendorizedGeneratedAssets
                    && ASMLiteGeneratedAssetMirrorService.ValidateVendorizedFolderForDelete(avatar, vendorizedDir).Success
                    && MatchesGeneratedRoot(vendorizedDir));
        }

        internal static bool TrySyncInstallPathRouting(ASMLiteComponent component, RoutingTransaction transaction = null)
        {
            var result = TrySyncInstallPathRoutingWithDiagnostics(component, transaction);
            if (!result.Success)
                Debug.LogError(result.ToLogString());

            return result.Success;
        }

        internal static ASMLiteBuildDiagnosticResult TrySyncInstallPathRoutingWithDiagnostics(ASMLiteComponent component, RoutingTransaction transaction = null)
        {
            if (component == null)
            {
                return ASMLiteBuildDiagnosticResult.Fail(
                    code: ASMLiteDiagnosticCodes.Build.InstallPrefixSyncFailed,
                    contextPath: "component",
                    remediation: "Pass a valid ASMLiteComponent before syncing install path wiring.");
            }

            // Prefab-instance managedReference overrides on VRCFury FullController are
            // brittle and explicitly warned about by VRCFury. For instance usage,
            // route install path through a dedicated MoveMenuItem helper component.
            if (PrefabUtility.IsPartOfPrefabInstance(component.gameObject))
                return TrySyncInstallPathMoveMenuRouting(component, transaction);

            return ASMLiteFullControllerWiring.TrySyncLiveMenuPrefixWithDiagnostics(component);
        }
    }
}
