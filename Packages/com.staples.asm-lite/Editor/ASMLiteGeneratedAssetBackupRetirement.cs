using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace ASMLite.Editor
{
    internal static class ASMLiteGeneratedAssetBackupRetirement
    {
        internal struct Inspection
        {
            internal string Folder;
            internal string SavedOwnerAsset;
            internal string FailureMessage;
            internal string FailureContext;
            internal int? SiblingConsumer;
        }

        internal static Inspection[] Inspect(
            VRCAvatarDescriptor avatar,
            bool forDeletion,
            Func<VRCAvatarDescriptor, string, bool> hasDescriptorReference,
            ASMLiteGeneratedAssetMirrorResult[] graphs)
        {
            Inspection[] inspections = null;
            int remaining = 0;
            for (int i = 0; i < graphs.Length; i++)
            {
                string folder = graphs[i]?.BackupPath;
                if (string.IsNullOrWhiteSpace(folder))
                    continue;
                (inspections ??= new Inspection[graphs.Length])[i].Folder = folder;
                remaining++;
            }
            if (inspections == null)
                return Array.Empty<Inspection>();

            int FindBackup(string path)
            {
                if (string.IsNullOrEmpty(path))
                    return -1;
                for (int i = 0; i < inspections.Length; i++)
                {
                    string folder = inspections[i].Folder;
                    if (folder != null && path.StartsWith(folder, StringComparison.Ordinal)
                        && (path.Length == folder.Length || path[folder.Length] == '/'))
                        return i;
                }
                return -1;
            }

            bool NeedsInspection(int i) => inspections[i].Folder != null && inspections[i].FailureMessage == null;

            void Block(int i, string message, string context, int? siblingConsumer = null)
            {
                inspections[i].FailureMessage = message;
                inspections[i].FailureContext = context;
                inspections[i].SiblingConsumer = siblingConsumer;
                remaining = forDeletion ? remaining - 1 : 0;
            }

            void BlockReference(int i, string consumer, int? siblingConsumer = null) => Block(i,
                $"[ASM-Lite] Generated-asset backup '{inspections[i].Folder}' is still referenced and cannot be deleted.",
                consumer, siblingConsumer);

            void InspectDescriptor(VRCAvatarDescriptor descriptor)
            {
                for (int i = 0; i < inspections.Length && remaining > 0; i++)
                {
                    if (NeedsInspection(i) && hasDescriptorReference(descriptor, inspections[i].Folder))
                        BlockReference(i, descriptor.gameObject.name);
                }
            }

            try
            {
                for (int i = 0; i < inspections.Length && remaining > 0; i++)
                {
                    string folder = inspections[i].Folder;
                    if (folder != null && !AssetDatabase.IsValidFolder(folder))
                        Block(i, "[ASM-Lite] Cannot verify a generated-asset backup because its folder is missing.", folder);
                }
                InspectDescriptor(avatar);
                if (remaining == 0)
                    return inspections;

                foreach (var descriptor in Resources.FindObjectsOfTypeAll<VRCAvatarDescriptor>())
                {
                    if (descriptor != avatar && IsLoadedSceneObject(descriptor))
                        InspectDescriptor(descriptor);
                    if (remaining == 0)
                        return inspections;
                }

                // Saved dependencies cannot see transient menus or unsaved VRCFury object references.
                foreach (var behaviour in Resources.FindObjectsOfTypeAll<MonoBehaviour>())
                {
                    if (behaviour == null || behaviour.GetType().FullName != "VF.Model.VRCFury"
                        || !IsLoadedSceneObject(behaviour))
                        continue;

                    using var serialized = new SerializedObject(behaviour);
                    using var property = serialized.GetIterator();
                    var visitedManagedReferences = new HashSet<long>();
                    bool enterChildren = true;
                    while (property.Next(enterChildren))
                    {
                        enterChildren = property.propertyType != SerializedPropertyType.ManagedReference
                            || visitedManagedReferences.Add(property.managedReferenceId);
                        if (property.propertyType != SerializedPropertyType.ObjectReference)
                            continue;
                        var referencedAsset = property.objectReferenceValue;
                        if (referencedAsset == null)
                            continue;
                        int i = FindBackup(AssetDatabase.GetAssetPath(referencedAsset));
                        if (i < 0 || !NeedsInspection(i))
                            continue;
                        BlockReference(i, behaviour.gameObject.name + " / " + property.propertyPath);
                        if (remaining == 0)
                            return inspections;
                    }
                }

                string ownerAssetPath = IsLoadedSceneObject(avatar)
                    ? PrefabStageUtility.GetPrefabStage(avatar.gameObject)?.assetPath ?? avatar.gameObject.scene.path
                    : string.Empty;
                foreach (string consumerPath in AssetDatabase.GetAllAssetPaths())
                {
                    if ((!consumerPath.StartsWith("Assets/", StringComparison.Ordinal)
                            && !consumerPath.StartsWith("Packages/", StringComparison.Ordinal))
                        || AssetDatabase.IsValidFolder(consumerPath))
                        continue;
                    int consumer = FindBackup(consumerPath);
                    if (consumer >= 0 && (!forDeletion || inspections.Length == 1))
                        continue;

                    // Every persisted edge has a source asset. Ignore self-edges, but before
                    // deletion a sibling can survive (retention, or a partial batch failure).
                    foreach (string dependency in AssetDatabase.GetDependencies(consumerPath, recursive: false))
                    {
                        int destination = FindBackup(dependency);
                        if (destination < 0 || destination == consumer || !NeedsInspection(destination))
                            continue;
                        if (string.Equals(consumerPath, ownerAssetPath, StringComparison.Ordinal))
                        {
                            inspections[destination].SavedOwnerAsset = consumerPath;
                            continue;
                        }
                        BlockReference(destination, consumerPath, consumer >= 0 ? (int?)consumer : null);
                        if (remaining == 0)
                            return inspections;
                    }
                }
            }
            catch (Exception ex)
            {
                string message = "[ASM-Lite] Cannot verify generated-asset backup references: " + ex.Message;
                string context = string.Join(", ", inspections.Where(inspection => inspection.Folder != null)
                    .Select(inspection => inspection.Folder));
                for (int i = 0; i < inspections.Length; i++)
                {
                    if (NeedsInspection(i))
                        Block(i, message, context);
                }
            }
            return inspections;
        }

        private static bool IsLoadedSceneObject(MonoBehaviour behaviour) =>
            behaviour != null && behaviour.gameObject.scene.IsValid() && behaviour.gameObject.scene.isLoaded;
    }
}
