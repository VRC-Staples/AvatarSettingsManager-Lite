using System;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace ASMLite.Editor
{
    /// <summary>
    /// ASMLitePrefabCreator: editor utility that builds the ASM-Lite prefab.
    ///
    /// Run via: ASM-Lite editor window > Add ASM-Lite Prefab
    ///
    /// Creates a GameObject with ASMLiteComponent plus deterministic VRCFury
    /// FullController wiring to generated ASM-Lite assets.
    /// </summary>
    public static class ASMLitePrefabCreator
    {
        internal static event Action<VRCAvatarDescriptor, GameObject> PrefabInstantiated;

        internal static GameObject InstantiateForAvatar(GameObject prefab, VRCAvatarDescriptor avatar, Transform parent)
        {
            var instance = PrefabUtility.InstantiatePrefab(prefab, parent) as GameObject;
            if (instance == null)
                return null;

            try
            {
                PrefabInstantiated?.Invoke(avatar, instance);
                return instance;
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(instance);
                throw;
            }
        }

        /// <summary>
        /// Detects stale pre-1.0.5 prefab state where a legacy "prms" child/object path
        /// can cause double parameter registration during bake.
        /// </summary>
        public static bool HasStalePrmsEntry(GameObject root)
        {
            return ProcessLegacyRegistrations(root, remove: false);
        }

        internal static bool ProcessLegacyRegistrations(GameObject root, bool remove)
        {
            if (root == null || root.GetComponent<ASMLiteComponent>() == null)
                return false;

            bool found = false;
            foreach (Transform child in root.transform)
            {
                if (!string.Equals(child.name, "prms", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(child.name, "ASMLite_prms", StringComparison.OrdinalIgnoreCase))
                    continue;

                foreach (var feature in child.GetComponents<MonoBehaviour>())
                {
                    if (feature == null || feature.GetType().FullName != "VF.Model.VRCFury")
                        continue;
                    using var serialized = new SerializedObject(feature);
                    if (serialized.FindProperty("content")?.managedReferenceValue?.GetType().FullName != "VF.Model.Feature.FullController"
                        || serialized.FindProperty(ASMLiteDriftProbe.ControllersArrayPath)?.arraySize != 0
                        || serialized.FindProperty(ASMLiteDriftProbe.MenuArrayPath)?.arraySize != 0
                        || serialized.FindProperty(ASMLiteDriftProbe.ControllerMirrorPath)?.objectReferenceValue != null
                        || serialized.FindProperty(ASMLiteDriftProbe.MenuMirrorPath)?.objectReferenceValue != null)
                        continue;

                    var registrations = serialized.FindProperty(ASMLiteDriftProbe.ParametersArrayPath);
                    var mirror = serialized.FindProperty(ASMLiteDriftProbe.ParametersMirrorPath);
                    if (registrations == null || registrations.arraySize > 1 || mirror == null)
                        continue;
                    var entry = serialized.FindProperty(ASMLiteDriftProbe.ParametersObjectRefPath)
                        ?? serialized.FindProperty(ASMLiteDriftProbe.ParameterObjectRefPath)
                        ?? serialized.FindProperty(ASMLiteDriftProbe.ParameterLegacyObjectRefPath);
                    var parameters = registrations.arraySize == 0 ? mirror.objectReferenceValue : entry?.objectReferenceValue;
                    if (parameters == null || AssetDatabase.GetAssetPath(parameters) != ASMLiteAssetPaths.ExprParams
                        || (mirror.objectReferenceValue != null && mirror.objectReferenceValue != parameters))
                        continue;

                    if (!remove)
                        return true;
                    // Remove only the redundant registration, never the host or its children.
                    registrations.ClearArray();
                    mirror.objectReferenceValue = null;
                    serialized.ApplyModifiedProperties();
                    found = true;
                }
            }
            return found;
        }

        /// <summary>
        /// Builds (or rebuilds) the ASM-Lite prefab asset.
        /// Called by <see cref="ASMLiteWindow"/> when the user clicks "Add ASM-Lite Prefab".
        /// </summary>
        public static void CreatePrefab()
        {
            // Ensure Prefabs directory exists
            if (!AssetDatabase.IsValidFolder("Packages/com.staples.asm-lite/Prefabs"))
                AssetDatabase.CreateFolder("Packages/com.staples.asm-lite", "Prefabs");

            var go = new GameObject("ASM-Lite");
            var component = go.AddComponent<ASMLiteComponent>();

            ASMLiteFullControllerWiring.ConfigurePrefabRoot(go, component);

            var prefab = PrefabUtility.SaveAsPrefabAsset(go, ASMLiteAssetPaths.Prefab);
            UnityEngine.Object.DestroyImmediate(go);

            if (prefab != null)
            {
                AssetDatabase.Refresh();
#if ASM_LITE_VERBOSE
                Debug.Log($"[ASM-Lite] Prefab created at {ASMLiteAssetPaths.Prefab}");
#endif
            }
            else
            {
                Debug.LogError($"[ASM-Lite] Failed to save prefab at {ASMLiteAssetPaths.Prefab}");
            }
        }

    }
}
