using System;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace ASMLite.Editor
{
    internal sealed class ASMLiteInstallationOwnership
    {
        private static readonly string[] s_variableFullControllerFields =
        {
            "content.version",
            ASMLiteDriftProbe.ControllerObjectRefPath, ASMLiteDriftProbe.ControllerMirrorPath,
            ASMLiteDriftProbe.MenuObjectRefPath, ASMLiteDriftProbe.MenuMirrorPath, ASMLiteDriftProbe.MenuPrefixPath,
            ASMLiteDriftProbe.ParametersObjectRefPath, ASMLiteDriftProbe.ParameterObjectRefPath,
            ASMLiteDriftProbe.ParameterLegacyObjectRefPath, ASMLiteDriftProbe.ParametersMirrorPath,
        };

        private readonly ASMLiteComponent _component;
        private readonly Component _fullController;
        private readonly GameObject _barePrefabRoot;
        private readonly GameObject _route;

        private ASMLiteInstallationOwnership(VRCAvatarDescriptor avatar, ASMLiteComponent component,
            Component fullController, GameObject barePrefabRoot, GameObject route)
        {
            Avatar = avatar;
            _component = component;
            _fullController = fullController;
            _barePrefabRoot = barePrefabRoot;
            _route = route;
            RoutingHelperCount = route != null ? 1 : 0;
        }

        internal VRCAvatarDescriptor Avatar { get; }
        internal int RoutingHelperCount { get; }

        internal static bool TryPlan(ASMLiteComponent component, bool forDetach,
            out ASMLiteInstallationOwnership plan, out string error)
        {
            plan = null;
            error = "[ASM-Lite] No live ASM-Lite installation under an avatar descriptor.";
            if (component == null || EditorUtility.IsPersistent(component) || !component.gameObject.scene.IsValid())
                return false;

            var avatar = component.GetComponentInParent<VRCAvatarDescriptor>(includeInactive: true);
            if (avatar == null || (forDetach && component.GetComponentInParent<VRCAvatarDescriptor>() != avatar))
                return false;

            foreach (var other in avatar.GetComponentsInChildren<ASMLiteComponent>(includeInactive: true))
            {
                if (other == component || other.GetComponentInParent<VRCAvatarDescriptor>(includeInactive: true) != avatar)
                    continue;
                error = "[ASM-Lite] More than one ASM-Lite installation belongs to this avatar. Keep one installation before retrying.";
                return false;
            }

            var host = component.gameObject;
            var template = AssetDatabase.LoadAssetAtPath<GameObject>(ASMLiteAssetPaths.Prefab);
            Component fullController = null;
            var parts = host.GetComponents<Component>();
            foreach (var part in parts)
            {
                if (part == null)
                {
                    error = "[ASM-Lite] The installation host has a missing script. Restore or remove it before retrying.";
                    return false;
                }
                if (!(part is MonoBehaviour behavior) || !ASMLiteFullControllerWiring.IsVrcFuryComponent(behavior))
                    continue;

                using var feature = new SerializedObject(part);
                using var content = ASMLiteFullControllerWiring.GetFullControllerContent(feature);
                bool hasLegacyFeatures = ASMLiteFullControllerWiring.HasLegacyFeatures(feature);
                if (content == null && !hasLegacyFeatures)
                    continue;

                // Only discard a FullController when both its generated enrollment and the rest
                // of its payload prove that it serves ASM-Lite alone.
                if (content == null || hasLegacyFeatures || fullController != null
                    || !ASMLiteMigrationContinuityService.HasOwnedGeneratedEnrollment(feature, avatar)
                    || !MatchesTemplatePayload(part, content, template))
                {
                    error = "[ASM-Lite] The installation host has VRCFury wiring not owned solely by ASM-Lite. Move unrelated features to another object before retrying.";
                    return false;
                }

                fullController = part;
            }

            bool bare = host != avatar.gameObject && host.transform.childCount == 0
                && parts.Length == (fullController == null ? 2 : 3)
                && template != null && PrefabUtility.GetNearestPrefabInstanceRoot(host) == host
                && PrefabUtility.GetCorrespondingObjectFromSource(host) == template
                && (PrefabUtility.GetOutermostPrefabInstanceRoot(host) == host
                    || PrefabUtility.IsAddedGameObjectOverride(host));
            if (!bare)
            {
                foreach (var part in parts)
                {
                    if (part == component || part == fullController)
                        continue;
                    foreach (RequireComponent requirement in Attribute.GetCustomAttributes(part.GetType(), typeof(RequireComponent)))
                    {
                        if (!DependsOnRemoval(requirement.m_Type0) && !DependsOnRemoval(requirement.m_Type1)
                            && !DependsOnRemoval(requirement.m_Type2))
                            continue;
                        error = $"[ASM-Lite] '{part.GetType().Name}' on the installation host requires an ASM-Lite component. Move it before retrying.";
                        return false;
                    }
                }
            }

            // Direct delivery still uses the menu route. A fresh window also reads it on recovery.
            GameObject route = null;
            if (!forDetach)
            {
                var avatarRoot = avatar.transform;
                for (int i = 0; i < avatarRoot.childCount; i++)
                {
                    var child = avatarRoot.GetChild(i);
                    if (!ASMLiteBuilder.IsOwnedRoutingHelper(component, avatar, child))
                        continue;
                    route = child.gameObject;
                    break;
                }
            }

            plan = new ASMLiteInstallationOwnership(avatar, component, fullController, bare ? host : null, route);
            error = string.Empty;
            return true;

            bool DependsOnRemoval(Type required) => required != null && (required.IsAssignableFrom(component.GetType())
                || (fullController != null && required.IsAssignableFrom(fullController.GetType())));
        }

        internal bool TryRemove(string undoLabel)
        {
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(undoLabel);
            bool removed = false;
            try
            {
                if (_route != null && !TryDestroy(_route))
                    return false;

                removed = _barePrefabRoot != null
                    ? TryDestroy(_barePrefabRoot)
                    : (_fullController == null || TryDestroy(_fullController)) && TryDestroy(_component);
                return removed;
            }
            finally
            {
                if (removed)
                    Undo.CollapseUndoOperations(group);
                else
                    Undo.RevertAllDownToGroup(group);
                Undo.IncrementCurrentGroup();
            }
        }

        private static bool TryDestroy(UnityEngine.Object target)
        {
            Undo.DestroyObjectImmediate(target);
            return target == null;
        }

        private static bool MatchesTemplatePayload(Component part, SerializedProperty content, GameObject template)
        {
            var templatePart = template != null ? template.GetComponent(part.GetType()) : null;
            if (templatePart == null)
                return false;

            using var templateFeature = new SerializedObject(templatePart);
            using var property = content.Copy();
            int contentDepth = content.depth;
            bool enterChildren = true;
            while (property.Next(enterChildren) && property.depth > contentDepth)
            {
                enterChildren = false;
                string path = property.propertyPath;
                foreach (string variablePath in s_variableFullControllerFields)
                {
                    if (variablePath.Length > path.Length && variablePath[path.Length] == '.'
                        && variablePath.StartsWith(path, StringComparison.Ordinal))
                    {
                        enterChildren = true;
                        break;
                    }
                }
                if (enterChildren || Array.IndexOf(s_variableFullControllerFields, path) >= 0)
                    continue;
                // Ignore schema version numbers in asset reference wrappers, not the other
                // metadata fields that can also designate assets.
                if (path.EndsWith(".version", StringComparison.Ordinal)
                    && Array.IndexOf(s_variableFullControllerFields, path.Substring(0, path.Length - ".version".Length) + ".objRef") >= 0)
                    continue;
                using var expected = templateFeature.FindProperty(path);
                if (expected == null || !SerializedProperty.DataEquals(property, expected))
                    return false;
            }
            return true;
        }
    }
}
