using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using ASMLite;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace ASMLite.Editor
{
    internal static class ASMLiteMigrationContinuityService
    {
        internal readonly struct ComponentCustomizationSnapshot
        {
            internal ComponentCustomizationSnapshot(
                int slotCount,
                IconMode iconMode,
                int selectedGearIndex,
                ActionIconMode actionIconMode,
                Texture2D customSaveIcon,
                Texture2D customLoadIcon,
                Texture2D customClearIcon,
                bool useCustomSlotIcons,
                Texture2D[] customIcons,
                bool useCustomRootIcon,
                Texture2D customRootIcon,
                bool useCustomRootName,
                string customRootName,
                string[] customPresetNames,
                string customPresetNameFormat,
                string customSaveLabel,
                string customLoadLabel,
                string customClearPresetLabel,
                string customConfirmLabel,
                bool useCustomInstallPath,
                string customInstallPath,
                bool useParameterExclusions,
                string[] excludedParameterNames,
                bool includeGoGoLocoEmoteParameters,
                bool useVendorizedGeneratedAssets,
                string vendorizedGeneratedAssetsPath)
            {
                SlotCount = slotCount;
                IconMode = iconMode;
                SelectedGearIndex = selectedGearIndex;
                ActionIconMode = actionIconMode;
                CustomSaveIcon = customSaveIcon;
                CustomLoadIcon = customLoadIcon;
                CustomClearIcon = customClearIcon;
                UseCustomSlotIcons = useCustomSlotIcons;
                CustomIcons = CloneTextures(customIcons);
                UseCustomRootIcon = useCustomRootIcon;
                CustomRootIcon = customRootIcon;
                UseCustomRootName = useCustomRootName;
                CustomRootName = NormalizeOptionalString(customRootName);
                CustomPresetNames = NormalizePresetNamesBySlot(customPresetNames, slotCount);
                CustomPresetNameFormat = NormalizeOptionalString(customPresetNameFormat);
                CustomSaveLabel = NormalizeOptionalString(customSaveLabel);
                CustomLoadLabel = NormalizeOptionalString(customLoadLabel);
                CustomClearPresetLabel = NormalizeOptionalString(customClearPresetLabel);
                CustomConfirmLabel = NormalizeOptionalString(customConfirmLabel);
                UseCustomInstallPath = useCustomInstallPath;
                CustomInstallPath = useCustomInstallPath ? NormalizeInstallPath(customInstallPath) : string.Empty;
                UseParameterExclusions = useParameterExclusions;
                ExcludedParameterNames = SanitizeExcludedParameterNames(excludedParameterNames);
                IncludeGoGoLocoEmoteParameters = includeGoGoLocoEmoteParameters;
                UseVendorizedGeneratedAssets = useVendorizedGeneratedAssets;
                VendorizedGeneratedAssetsPath = NormalizeOptionalString(vendorizedGeneratedAssetsPath);
            }

            internal int SlotCount { get; }
            internal IconMode IconMode { get; }
            internal int SelectedGearIndex { get; }
            internal ActionIconMode ActionIconMode { get; }
            internal Texture2D CustomSaveIcon { get; }
            internal Texture2D CustomLoadIcon { get; }
            internal Texture2D CustomClearIcon { get; }
            internal bool UseCustomSlotIcons { get; }
            internal Texture2D[] CustomIcons { get; }
            internal bool UseCustomRootIcon { get; }
            internal Texture2D CustomRootIcon { get; }
            internal bool UseCustomRootName { get; }
            internal string CustomRootName { get; }
            internal string[] CustomPresetNames { get; }
            internal string CustomPresetNameFormat { get; }
            internal string CustomSaveLabel { get; }
            internal string CustomLoadLabel { get; }
            internal string CustomClearPresetLabel { get; }
            internal string CustomConfirmLabel { get; }
            internal bool UseCustomInstallPath { get; }
            internal string CustomInstallPath { get; }
            internal bool UseParameterExclusions { get; }
            internal string[] ExcludedParameterNames { get; }
            internal bool IncludeGoGoLocoEmoteParameters { get; }
            internal bool UseVendorizedGeneratedAssets { get; }
            internal string VendorizedGeneratedAssetsPath { get; }
        }

        internal readonly struct InstallPathAdoptionResult
        {
            internal InstallPathAdoptionResult(bool adopted, string adoptedInstallPrefix, int removedMoveComponents)
            {
                Adopted = adopted;
                AdoptedInstallPrefix = adoptedInstallPrefix ?? string.Empty;
                RemovedMoveComponents = removedMoveComponents;
            }

            internal bool Adopted { get; }
            internal string AdoptedInstallPrefix { get; }
            internal int RemovedMoveComponents { get; }
            internal bool HasChanges => Adopted || RemovedMoveComponents > 0;
        }

        private readonly struct ParsedBackupName
        {
            internal ParsedBackupName(int slot, string sourceParamName)
            {
                Slot = slot;
                SourceParamName = sourceParamName;
            }

            internal int Slot { get; }
            internal string SourceParamName { get; }
        }

        internal static ComponentCustomizationSnapshot CaptureCustomizationSnapshot(ASMLiteComponent component)
        {
            if (component == null)
                return default;

            return new ComponentCustomizationSnapshot(
                component.slotCount,
                component.iconMode,
                component.selectedGearIndex,
                component.actionIconMode,
                component.customSaveIcon,
                component.customLoadIcon,
                component.customClearIcon,
                component.useCustomSlotIcons,
                component.customIcons,
                component.useCustomRootIcon,
                component.customRootIcon,
                component.useCustomRootName,
                component.customRootName,
                component.customPresetNames,
                component.customPresetNameFormat,
                component.customSaveLabel,
                component.customLoadLabel,
                component.customClearPresetLabel,
                component.customConfirmLabel,
                component.useCustomInstallPath,
                component.customInstallPath,
                component.useParameterExclusions,
                component.excludedParameterNames,
                component.includeGoGoLocoEmoteParameters,
                component.useVendorizedGeneratedAssets,
                component.vendorizedGeneratedAssetsPath);
        }

        internal static void ApplyCustomizationSnapshot(ASMLiteComponent component, ComponentCustomizationSnapshot snapshot)
        {
            if (component == null)
                return;

            component.slotCount = snapshot.SlotCount;
            component.iconMode = snapshot.IconMode;
            component.selectedGearIndex = snapshot.SelectedGearIndex;
            component.actionIconMode = snapshot.ActionIconMode;
            component.customSaveIcon = snapshot.CustomSaveIcon;
            component.customLoadIcon = snapshot.CustomLoadIcon;
            component.customClearIcon = snapshot.CustomClearIcon;
            component.useCustomSlotIcons = snapshot.UseCustomSlotIcons;
            component.customIcons = CloneTextures(snapshot.CustomIcons);
            component.useCustomRootIcon = snapshot.UseCustomRootIcon;
            component.customRootIcon = snapshot.CustomRootIcon;
            component.useCustomRootName = snapshot.UseCustomRootName;
            component.customRootName = snapshot.CustomRootName;
            component.customPresetNames = CloneStrings(snapshot.CustomPresetNames);
            component.customPresetNameFormat = snapshot.CustomPresetNameFormat;
            component.customSaveLabel = snapshot.CustomSaveLabel;
            component.customLoadLabel = snapshot.CustomLoadLabel;
            component.customClearPresetLabel = snapshot.CustomClearPresetLabel;
            component.customConfirmLabel = snapshot.CustomConfirmLabel;
            component.useCustomInstallPath = snapshot.UseCustomInstallPath;
            component.customInstallPath = snapshot.CustomInstallPath;
            component.useParameterExclusions = snapshot.UseParameterExclusions;
            component.excludedParameterNames = SanitizeExcludedParameterNames(snapshot.ExcludedParameterNames);
            component.includeGoGoLocoEmoteParameters = snapshot.IncludeGoGoLocoEmoteParameters;
            component.useVendorizedGeneratedAssets = snapshot.UseVendorizedGeneratedAssets;
            component.vendorizedGeneratedAssetsPath = snapshot.VendorizedGeneratedAssetsPath;
        }

        internal static InstallPathAdoptionResult TryAdoptInstallPathFromMoveMenu(
            ASMLiteComponent component,
            VRCAvatarDescriptor avatar,
            bool consumeLegacyMoveMenuHelpers = true)
        {
            if (component == null || avatar == null)
                return default;

            string effectiveRootName = ASMLiteBuilder.ResolveEffectiveRootControlName(component);
            if (string.IsNullOrWhiteSpace(effectiveRootName))
                return default;

            var remaps = GetVrcFuryMoveMenuPathRemaps(avatar);
            if (remaps.Count == 0)
                return default;

            string normalizedRoot = NormalizeSlashPath(effectiveRootName);
            string matchedDestination = null;
            foreach (var kv in remaps)
            {
                if (!string.Equals(NormalizeSlashPath(kv.Key), normalizedRoot, StringComparison.Ordinal))
                    continue;

                matchedDestination = kv.Value;
                break;
            }

            if (string.IsNullOrWhiteSpace(matchedDestination))
                return default;

            if (!TryResolveInstallPrefixFromMovedRootPath(effectiveRootName, matchedDestination, out string resolvedPrefix))
                return default;

            var currentSnapshot = CaptureCustomizationSnapshot(component);
            string normalizedPrefix = ASMLiteFullControllerInstallPathHelper.ResolveEffectivePrefix(true, resolvedPrefix);
            bool changedComponent = !currentSnapshot.UseCustomInstallPath
                || !string.Equals(currentSnapshot.CustomInstallPath, normalizedPrefix, StringComparison.Ordinal);

            if (changedComponent)
            {
                Undo.RecordObject(component, "Adopt ASM-Lite Install Path From Move Menu");
                var adoptedSnapshot = new ComponentCustomizationSnapshot(
                    currentSnapshot.SlotCount,
                    currentSnapshot.IconMode,
                    currentSnapshot.SelectedGearIndex,
                    currentSnapshot.ActionIconMode,
                    currentSnapshot.CustomSaveIcon,
                    currentSnapshot.CustomLoadIcon,
                    currentSnapshot.CustomClearIcon,
                    currentSnapshot.UseCustomSlotIcons,
                    currentSnapshot.CustomIcons,
                    currentSnapshot.UseCustomRootIcon,
                    currentSnapshot.CustomRootIcon,
                    currentSnapshot.UseCustomRootName,
                    currentSnapshot.CustomRootName,
                    currentSnapshot.CustomPresetNames,
                    currentSnapshot.CustomPresetNameFormat,
                    currentSnapshot.CustomSaveLabel,
                    currentSnapshot.CustomLoadLabel,
                    currentSnapshot.CustomClearPresetLabel,
                    currentSnapshot.CustomConfirmLabel,
                    true,
                    normalizedPrefix,
                    currentSnapshot.UseParameterExclusions,
                    currentSnapshot.ExcludedParameterNames,
                    currentSnapshot.IncludeGoGoLocoEmoteParameters,
                    currentSnapshot.UseVendorizedGeneratedAssets,
                    currentSnapshot.VendorizedGeneratedAssetsPath);
                ApplyCustomizationSnapshot(component, adoptedSnapshot);
                EditorUtility.SetDirty(component);
            }

            int removedMoveComponents = consumeLegacyMoveMenuHelpers
                ? RemoveMatchingMoveMenuHelpers(avatar, normalizedRoot)
                : 0;
            return new InstallPathAdoptionResult(changedComponent, normalizedPrefix, removedMoveComponents);
        }

        internal static int CountMatchingMoveMenuHelpers(ASMLiteComponent component, VRCAvatarDescriptor avatar)
        {
            if (!TryResolveNormalizedEffectiveRoot(component, out string normalizedRoot))
                return 0;

            return CountMatchingMoveMenuHelpers(avatar, normalizedRoot);
        }

        internal static int RemoveMatchingMoveMenuHelpers(ASMLiteComponent component, VRCAvatarDescriptor avatar)
        {
            if (!TryResolveNormalizedEffectiveRoot(component, out string normalizedRoot))
                return 0;

            return RemoveMatchingMoveMenuHelpers(avatar, normalizedRoot);
        }

        internal static bool TryResolveInstallPathPrefixFromMoveMenu(
            VRCAvatarDescriptor avatar,
            string effectiveRootName,
            out string resolvedInstallPrefix)
        {
            resolvedInstallPrefix = string.Empty;
            if (avatar == null || string.IsNullOrWhiteSpace(effectiveRootName))
                return false;

            var remaps = GetVrcFuryMoveMenuPathRemaps(avatar);
            string normalizedRoot = NormalizeSlashPath(effectiveRootName);
            foreach (var kv in remaps)
            {
                if (!string.Equals(NormalizeSlashPath(kv.Key), normalizedRoot, StringComparison.Ordinal))
                    continue;

                if (!TryResolveInstallPrefixFromMovedRootPath(effectiveRootName, kv.Value, out string rawPrefix))
                    return false;

                resolvedInstallPrefix = ASMLiteFullControllerInstallPathHelper.ResolveEffectivePrefix(true, rawPrefix);
                return true;
            }

            Transform routingTransform = avatar.transform.Find("ASM-Lite Install Path Routing");
            if (routingTransform == null)
                return false;

            var routingVf = FindLiveVrcFuryBehaviour(routingTransform.gameObject);
            if (routingVf == null)
                return false;

            var so = new SerializedObject(routingVf);
            so.Update();
            var fromProp = so.FindProperty("content.fromPath");
            var toProp = so.FindProperty("content.toPath");
            if (fromProp == null || toProp == null
                || fromProp.propertyType != SerializedPropertyType.String
                || toProp.propertyType != SerializedPropertyType.String)
            {
                return false;
            }

            string helperFromPath = NormalizeSlashPath(fromProp.stringValue);
            string helperToPath = NormalizeSlashPath(toProp.stringValue);
            if (!string.Equals(helperFromPath, normalizedRoot, StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(helperToPath))
            {
                return false;
            }

            if (!TryResolveInstallPrefixFromMovedRootPath(effectiveRootName, helperToPath, out string helperRawPrefix))
                return false;

            resolvedInstallPrefix = ASMLiteFullControllerInstallPathHelper.ResolveEffectivePrefix(true, helperRawPrefix);
            return true;
        }

        internal static ASMLiteMigrationOutcomeReport CreateOutcomeReport(
            ASMLiteBuilder.LegacyAliasContinuityReport continuityReport,
            ASMLiteBuilder.RebuildMigrationReport rebuildReport,
            InstallPathAdoptionResult adoptionResult)
        {
            return new ASMLiteMigrationOutcomeReport(
                continuityReport.MappedCount,
                continuityReport.MirroredCount,
                continuityReport.UnmatchedCount,
                continuityReport.MalformedCount,
                rebuildReport.StaleVrcFuryRemoved,
                rebuildReport.Cleanup.FxLayersRemoved,
                rebuildReport.Cleanup.FxParamsRemoved,
                rebuildReport.Cleanup.ExprParamsRemoved,
                rebuildReport.Cleanup.MenuControlsRemoved,
                adoptionResult.Adopted,
                adoptionResult.AdoptedInstallPrefix,
                adoptionResult.RemovedMoveComponents);
        }

        internal static ASMLiteBuilder.BackupNamePlan BuildBackupNamePlan(
            int slotCount,
            List<VRCExpressionParameters.Parameter> avatarParams,
            VRCExpressionParameters.Parameter[] existingParameters,
            ASMLiteToggleNameBroker.GlobalParamMapping[] brokerMappings,
            HashSet<string> excludedCanonicalNames)
        {
            var sources = new List<VRCExpressionParameters.Parameter>(avatarParams.Count);
            var sourceTypes = new Dictionary<string, VRCExpressionParameters.ValueType>(StringComparer.Ordinal);
            foreach (var param in avatarParams)
            {
                if (param == null || string.IsNullOrWhiteSpace(param.name))
                    continue;

                // Match AddSlotLayer: the first discovered parameter owns this name.
                if (sourceTypes.TryAdd(param.name, param.valueType))
                    sources.Add(param);
            }

            var mappingByOriginal = new Dictionary<string, string>(StringComparer.Ordinal);
            if (brokerMappings != null)
            {
                for (int i = 0; i < brokerMappings.Length; i++)
                {
                    var mapping = brokerMappings[i];
                    if (string.IsNullOrWhiteSpace(mapping.OriginalGlobalParam))
                        continue;
                    if (string.IsNullOrWhiteSpace(mapping.AssignedGlobalParam))
                        continue;
                    if (!mappingByOriginal.ContainsKey(mapping.OriginalGlobalParam))
                        mappingByOriginal.Add(mapping.OriginalGlobalParam, mapping.AssignedGlobalParam);
                }
            }

            var backups = new List<VRCExpressionParameters.Parameter>(slotCount * sources.Count);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int slot = 1; slot <= slotCount; slot++)
            {
                foreach (var source in sources)
                {
                    string name = $"ASMLite_Bak_S{slot}_{source.name}";
                    seen.Add(name);
                    backups.Add(CreateSavedBackup(name, source));
                }
            }

            int mappedCount = 0;
            int unmatchedCount = 0;
            int malformedCount = 0;
            var bindings = new List<ASMLiteBuilder.LegacyAliasBinding>();

            if (existingParameters != null)
            {
                foreach (var existing in existingParameters)
                {
                    string existingName = existing?.name;
                    if (string.IsNullOrWhiteSpace(existingName))
                        continue;
                    if (!existingName.StartsWith("ASMLite_Bak_", StringComparison.Ordinal))
                        continue;

                    if (!TryParseBackupName(existingName, out var parsed))
                    {
                        malformedCount++;
                        continue;
                    }

                    if (excludedCanonicalNames != null
                        && excludedCanonicalNames.Count > 0
                        && excludedCanonicalNames.Contains(parsed.SourceParamName))
                    {
                        continue;
                    }

                    bool unclaimed = seen.Add(existingName);
                    if (unclaimed)
                        backups.Add(CreateSavedBackup(existingName, existing));

                    if (!mappingByOriginal.TryGetValue(parsed.SourceParamName, out string assignedSourceName))
                    {
                        if (!sourceTypes.ContainsKey(parsed.SourceParamName))
                            unmatchedCount++;
                        continue;
                    }

                    if (!sourceTypes.TryGetValue(assignedSourceName, out var assignedType))
                    {
                        unmatchedCount++;
                        continue;
                    }

                    mappedCount++;
                    // Reserve every active canonical cell before wiring aliases. Keep
                    // incompatible or inactive legacy storage intact, with no driver access.
                    if (unclaimed && parsed.Slot <= slotCount && existing.valueType == assignedType)
                        bindings.Add(new ASMLiteBuilder.LegacyAliasBinding(parsed.Slot, assignedSourceName, existingName));
                }
            }

            var report = new ASMLiteBuilder.LegacyAliasContinuityReport(mappedCount, bindings.Count, unmatchedCount, malformedCount);
            return new ASMLiteBuilder.BackupNamePlan(backups, bindings, report);
        }

        private static VRCExpressionParameters.Parameter CreateSavedBackup(
            string name, VRCExpressionParameters.Parameter source)
        {
            return new VRCExpressionParameters.Parameter
            {
                name = name,
                valueType = source.valueType,
                defaultValue = source.defaultValue,
                saved = true,
                networkSynced = false,
            };
        }

        private static bool IsGeneratedSourceAsset(VRCAvatarDescriptor avatar, UnityEngine.Object asset)
        {
            string path = AssetDatabase.GetAssetPath(asset);
            string folder = ASMLiteGeneratedOwnershipPolicy.NormalizeAssetPath(System.IO.Path.GetDirectoryName(path));
            return ASMLiteGeneratedOwnershipPolicy.PathStartsWith(path, ASMLiteAssetPaths.GeneratedDir)
                || ASMLiteGeneratedAssetMirrorService.IsOwnedWorkingFolder(avatar, folder)
                || ASMLiteGeneratedAssetMirrorService.ValidateVendorizedFolderForDelete(avatar, folder).Success;
        }

        internal static int MigrateStaleVRCFuryComponentsWithReport(ASMLiteComponent component)
        {
            if (component == null || EditorUtility.IsPersistent(component))
                return 0;

            var host = component.gameObject;
            var avatar = component.GetComponentInParent<VRCAvatarDescriptor>(true);
            var survivors = new List<MonoBehaviour>();
            int removedCount = 0;
            foreach (var candidate in host.GetComponents<MonoBehaviour>())
            {
                if (!ASMLiteFullControllerWiring.IsVrcFuryComponent(candidate))
                    continue;

                using var serialized = new SerializedObject(candidate);
                using var content = ASMLiteFullControllerWiring.GetFullControllerContent(serialized);
                if (content == null || ASMLiteFullControllerWiring.HasLegacyFeatures(serialized)
                    || !HasOwnedGeneratedEnrollment(serialized, avatar))
                    continue;

                bool inherited = PrefabUtility.GetCorrespondingObjectFromSource(candidate) != null;
                bool duplicate = false;
                for (int i = 0; i < survivors.Count; i++)
                {
                    var survivor = survivors[i];
                    if (survivor.GetType() != candidate.GetType() || survivor.enabled != candidate.enabled
                        || survivor.hideFlags != candidate.hideFlags)
                        continue;

                    using var other = new SerializedObject(survivor);
                    using var otherContent = ASMLiteFullControllerWiring.GetFullControllerContent(other);
                    if (!HasEqualFeatureData(content, otherContent))
                        continue;

                    // Keep inheritable feature data on its source, not as a removal override.
                    if (!inherited)
                        UnityEngine.Object.DestroyImmediate(candidate);
                    else if (PrefabUtility.GetCorrespondingObjectFromSource(survivor) == null)
                    {
                        UnityEngine.Object.DestroyImmediate(survivor);
                        survivors[i] = candidate;
                    }
                    else
                        continue;

                    duplicate = true;
                    removedCount++;
                    break;
                }

                if (!duplicate)
                    survivors.Add(candidate);
            }

            if (removedCount != 0)
                EditorUtility.SetDirty(host);
            return removedCount;
        }

        internal static bool HasOwnedGeneratedEnrollment(SerializedObject serialized, VRCAvatarDescriptor avatar)
        {
            bool HasOne(string path)
            {
                var array = serialized.FindProperty(path);
                return array != null && array.isArray && array.arraySize == 1;
            }

            if (!HasOne(ASMLiteDriftProbe.ControllersArrayPath) || !HasOne(ASMLiteDriftProbe.MenuArrayPath)
                || !HasOne(ASMLiteDriftProbe.ParametersArrayPath))
                return false;

            var fxType = serialized.FindProperty(ASMLiteDriftProbe.ControllerTypePath);
            if (fxType == null || fxType.intValue != 5)
                return false;

            string fx = ASMLiteFullControllerWiring.ReadAssetReferencePath(serialized.FindProperty(ASMLiteDriftProbe.ControllerObjectRefPath));
            if (Path.GetFileName(fx) != Path.GetFileName(ASMLiteAssetPaths.FXController))
                return false;

            string directory = ASMLiteGeneratedOwnershipPolicy.NormalizeAssetPath(Path.GetDirectoryName(fx));
            string menu = ASMLiteAssetPaths.InGeneratedDirectory(directory, ASMLiteAssetPaths.Menu);
            string parameters = ASMLiteAssetPaths.InGeneratedDirectory(directory, ASMLiteAssetPaths.ExprParams);
            if (ASMLiteFullControllerWiring.ReadAssetReferencePath(serialized.FindProperty(ASMLiteDriftProbe.MenuObjectRefPath)) != menu
                || !IsMatchingOrEmpty(ASMLiteDriftProbe.ControllerMirrorPath, fx)
                || !IsMatchingOrEmpty(ASMLiteDriftProbe.MenuMirrorPath, menu)
                || !IsMatchingOrEmpty(ASMLiteDriftProbe.ParametersMirrorPath, parameters))
                return false;

            bool hasParameters = false;
            foreach (string path in new[] { ASMLiteDriftProbe.ParametersObjectRefPath, ASMLiteDriftProbe.ParameterObjectRefPath,
                ASMLiteDriftProbe.ParameterLegacyObjectRefPath })
            {
                if (!IsMatchingOrEmpty(path, parameters))
                    return false;
                hasParameters |= ASMLiteFullControllerWiring.ReadAssetReferencePath(serialized.FindProperty(path)) == parameters;
            }

            return hasParameters && (directory == ASMLiteAssetPaths.GeneratedDir
                || (ASMLiteGeneratedOwnershipPolicy.PathStartsWith(directory, ASMLiteGeneratedOwnershipPolicy.VendorizedGeneratedAssetsRoot)
                    && (ASMLiteGeneratedAssetMirrorService.IsOwnedWorkingFolder(avatar, directory)
                        || ASMLiteGeneratedAssetMirrorService.ValidateVendorizedFolderForDelete(avatar, directory).Success)));

            bool IsMatchingOrEmpty(string propertyPath, string expected)
            {
                var property = serialized.FindProperty(propertyPath);
                return property == null || (property.propertyType == SerializedPropertyType.ObjectReference
                    && (ASMLiteFullControllerWiring.ReadAssetReferencePath(property) == expected
                        || (property.objectReferenceValue == null && property.objectReferenceInstanceIDValue == 0)));
            }
        }

        private static bool HasEqualFeatureData(SerializedProperty left, SerializedProperty right)
        {
            // Compare fields, not SerializeReference IDs (which are local to each host component).
            using var a = left.Copy();
            using var b = right.Copy();
            int depth = left.depth + 1;
            bool hasA = a.Next(true) && a.depth == depth;
            bool hasB = b.Next(true) && b.depth == depth;
            while (hasA && hasB)
            {
                if (a.name != b.name || !SerializedProperty.DataEquals(a, b))
                    return false;
                hasA = a.Next(false) && a.depth == depth;
                hasB = b.Next(false) && b.depth == depth;
            }
            return hasA == hasB;
        }

        internal static ASMLiteBuilder.RebuildMigrationReport PrepareRevertedDeliveryRebuild(ASMLiteComponent component)
        {
            if (component == null)
            {
                var emptyCleanup = new ASMLiteBuilder.CleanupReport(0, 0, 0, 0, descriptorMissing: true);
                return new ASMLiteBuilder.RebuildMigrationReport(0, emptyCleanup, componentMissing: true, avatarDescriptorFound: false);
            }

            int staleVfRemoved = MigrateStaleVRCFuryComponentsWithReport(component);

            var avDesc = component.GetComponentInParent<VRCAvatarDescriptor>();
            bool avatarDescriptorFound = avDesc != null;
            var cleanup = CleanUpAvatarAssetsWithReport(avDesc);
            return new ASMLiteBuilder.RebuildMigrationReport(staleVfRemoved, cleanup, componentMissing: false, avatarDescriptorFound: avatarDescriptorFound);
        }

        internal static int UnlinkGeneratedFxLayers(AnimatorController controller)
        {
            // RemoveLayer destroys hidden state machines. A rollback snapshot
            // holds references to those same subassets, not a deep graph copy.
            var layers = controller.layers;
            int kept = 0;
            for (int i = 0; i < layers.Length; i++)
            {
                if (!ASMLiteGeneratedOwnershipPolicy.IsGeneratedFxLayer(layers[i]))
                    layers[kept++] = layers[i];
            }
            int removed = layers.Length - kept;
            if (removed != 0)
            {
                Array.Resize(ref layers, kept);
                controller.layers = layers;
            }
            return removed;
        }

        internal static ASMLiteBuilder.CleanupReport CleanUpAvatarAssetsWithReport(VRCAvatarDescriptor avDesc)
        {
            if (avDesc == null)
                return new ASMLiteBuilder.CleanupReport(0, 0, 0, 0, descriptorMissing: true);

            int removedFxLayers = 0;
            int removedFxParams = 0;
            int removedExprParams = 0;
            int removedMenuControls = 0;

            for (int i = 0; i < avDesc.baseAnimationLayers.Length; i++)
            {
                if (avDesc.baseAnimationLayers[i].type != VRCAvatarDescriptor.AnimLayerType.FX)
                    continue;

                var ctrl = avDesc.baseAnimationLayers[i].animatorController as AnimatorController;
                if (ctrl == null)
                    break;
                if (IsGeneratedSourceAsset(avatar: avDesc, asset: ctrl))
                    break;

                removedFxLayers = UnlinkGeneratedFxLayers(ctrl);

                bool removed;
                do
                {
                    removed = false;
                    foreach (var parameter in ctrl.parameters)
                    {
                        if (string.IsNullOrEmpty(parameter.name))
                            continue;
                        if (!ASMLiteGeneratedOwnershipPolicy.IsGeneratedFxParameter(parameter))
                            continue;

                        ctrl.RemoveParameter(parameter);
                        removedFxParams++;
                        removed = true;
                        break;
                    }
                } while (removed);

                EditorUtility.SetDirty(ctrl);
                break;
            }

            var exprParams = avDesc.expressionParameters;
            if (exprParams != null && exprParams.parameters != null
                && !IsGeneratedSourceAsset(avDesc, exprParams))
            {
                var filtered = new List<VRCExpressionParameters.Parameter>(exprParams.parameters.Length);
                foreach (var parameter in exprParams.parameters)
                {
                    if (parameter == null || string.IsNullOrEmpty(parameter.name))
                        continue;

                    if (ASMLiteGeneratedOwnershipPolicy.IsGeneratedExpressionParameter(parameter))
                    {
                        removedExprParams++;
                        continue;
                    }

                    filtered.Add(parameter);
                }

                exprParams.parameters = filtered.ToArray();
                EditorUtility.SetDirty(exprParams);
            }

            var rootMenu = avDesc.expressionsMenu;
            if (rootMenu != null && rootMenu.controls != null
                && !IsGeneratedSourceAsset(avDesc, rootMenu))
            {
                for (int i = rootMenu.controls.Count - 1; i >= 0; i--)
                {
                    var control = rootMenu.controls[i];
                    if (!ASMLiteGeneratedOwnershipPolicy.IsGeneratedRootMenuControl(control, avDesc))
                        continue;

                    rootMenu.controls.RemoveAt(i);
                    removedMenuControls++;
                }

                EditorUtility.SetDirty(rootMenu);
            }

            AssetDatabase.SaveAssets();
            return new ASMLiteBuilder.CleanupReport(removedFxLayers, removedFxParams, removedExprParams, removedMenuControls, descriptorMissing: false);
        }

        private static bool TryResolveNormalizedEffectiveRoot(ASMLiteComponent component, out string normalizedRoot)
        {
            normalizedRoot = string.Empty;
            if (component == null)
                return false;

            string effectiveRootName = ASMLiteBuilder.ResolveEffectiveRootControlName(component);
            if (string.IsNullOrWhiteSpace(effectiveRootName))
                return false;

            normalizedRoot = NormalizeSlashPath(effectiveRootName);
            return !string.IsNullOrWhiteSpace(normalizedRoot);
        }

        private static int CountMatchingMoveMenuHelpers(VRCAvatarDescriptor avatar, string normalizedRoot)
        {
            return CountOrRemoveMatchingMoveMenuHelpers(avatar, normalizedRoot, removeMatchingHelpers: false);
        }

        private static int RemoveMatchingMoveMenuHelpers(VRCAvatarDescriptor avatar, string normalizedRoot)
        {
            return CountOrRemoveMatchingMoveMenuHelpers(avatar, normalizedRoot, removeMatchingHelpers: true);
        }

        private static int CountOrRemoveMatchingMoveMenuHelpers(
            VRCAvatarDescriptor avatar,
            string normalizedRoot,
            bool removeMatchingHelpers)
        {
            if (avatar == null || string.IsNullOrWhiteSpace(normalizedRoot))
                return 0;

            int removedMoveComponents = 0;
            var behaviours = avatar.GetComponentsInChildren<MonoBehaviour>(includeInactive: true);
            for (int i = 0; i < behaviours.Length; i++)
            {
                var behaviour = behaviours[i];
                if (behaviour == null)
                    continue;

                var type = behaviour.GetType();
                if (type == null || !string.Equals(type.FullName, "VF.Model.VRCFury", StringComparison.Ordinal))
                    continue;

                if (string.Equals(behaviour.gameObject.name, "ASM-Lite Install Path Routing", StringComparison.Ordinal))
                    continue;

                var so = new SerializedObject(behaviour);
                so.Update();

                var content = so.FindProperty("content");
                if (content == null || content.propertyType != SerializedPropertyType.ManagedReference)
                    continue;

                string managedRefType = content.managedReferenceFullTypename;
                if (string.IsNullOrWhiteSpace(managedRefType)
                    || managedRefType.IndexOf("MoveMenuItem", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                var fromProp = so.FindProperty("content.fromPath");
                if (fromProp == null || fromProp.propertyType != SerializedPropertyType.String)
                    continue;

                string fromPath = NormalizeSlashPath(fromProp.stringValue);
                if (!string.Equals(fromPath, normalizedRoot, StringComparison.Ordinal))
                    continue;

                if (removeMatchingHelpers)
                    Undo.DestroyObjectImmediate(behaviour);

                removedMoveComponents++;
            }

            return removedMoveComponents;
        }

        private static MonoBehaviour FindLiveVrcFuryBehaviour(GameObject gameObject)
        {
            if (gameObject == null)
                return null;

            var behaviours = gameObject.GetComponents<MonoBehaviour>();
            for (int i = 0; i < behaviours.Length; i++)
            {
                var behaviour = behaviours[i];
                if (behaviour == null)
                    continue;

                var type = behaviour.GetType();
                if (type != null && string.Equals(type.FullName, "VF.Model.VRCFury", StringComparison.Ordinal))
                    return behaviour;
            }

            return null;
        }

        private static Dictionary<string, string> GetVrcFuryMoveMenuPathRemaps(VRCAvatarDescriptor avatar)
        {
            var remaps = new Dictionary<string, string>(StringComparer.Ordinal);
            if (avatar == null)
                return remaps;

            var behaviours = avatar.GetComponentsInChildren<MonoBehaviour>(includeInactive: true);
            for (int i = 0; i < behaviours.Length; i++)
            {
                var behaviour = behaviours[i];
                if (behaviour == null)
                    continue;

                var type = behaviour.GetType();
                if (type == null || !string.Equals(type.FullName, "VF.Model.VRCFury", StringComparison.Ordinal))
                    continue;

                var so = new SerializedObject(behaviour);
                var iterator = so.GetIterator();
                if (!iterator.NextVisible(true))
                    continue;

                var seenPaths = new HashSet<string>(StringComparer.Ordinal);
                do
                {
                    if (iterator.propertyType != SerializedPropertyType.ManagedReference)
                        continue;

                    string managedRefType = iterator.managedReferenceFullTypename;
                    if (string.IsNullOrWhiteSpace(managedRefType)
                        || managedRefType.IndexOf("MoveMenuItem", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        continue;
                    }

                    string managedPath = iterator.propertyPath;
                    if (!seenPaths.Add(managedPath))
                        continue;

                    var fromProp = so.FindProperty(managedPath + ".fromPath");
                    var toProp = so.FindProperty(managedPath + ".toPath");
                    if (fromProp == null || toProp == null)
                        continue;
                    if (fromProp.propertyType != SerializedPropertyType.String
                        || toProp.propertyType != SerializedPropertyType.String)
                    {
                        continue;
                    }

                    string fromPath = NormalizeSlashPath(fromProp.stringValue);
                    string toPath = NormalizeSlashPath(toProp.stringValue);
                    if (string.IsNullOrWhiteSpace(toPath))
                        continue;

                    if (!remaps.ContainsKey(fromPath ?? string.Empty))
                        remaps[fromPath ?? string.Empty] = toPath;
                } while (iterator.NextVisible(true));
            }

            return remaps;
        }

        internal static bool IsBackupNameForSlot(string backupName, int slot)
            => TryParseBackupName(backupName, out var parsed) && parsed.Slot == slot;

        private static bool TryParseBackupName(string backupName, out ParsedBackupName parsed)
        {
            parsed = default;
            if (string.IsNullOrWhiteSpace(backupName) || !backupName.StartsWith("ASMLite_Bak_S", StringComparison.Ordinal))
                return false;

            int separator = backupName.IndexOf('_', "ASMLite_Bak_S".Length);
            if (separator < 0)
                return false;

            string slotText = backupName.Substring("ASMLite_Bak_S".Length, separator - "ASMLite_Bak_S".Length);
            if (!int.TryParse(slotText, out int slot) || slot <= 0)
                return false;

            string source = backupName.Substring(separator + 1);
            if (string.IsNullOrWhiteSpace(source))
                return false;

            parsed = new ParsedBackupName(slot, source);
            return true;
        }

        private static bool TryResolveInstallPrefixFromMovedRootPath(string rootControlName, string movedDestinationPath, out string installPrefix)
        {
            installPrefix = string.Empty;

            string root = NormalizeOptionalString(rootControlName);
            string destination = NormalizeSlashPath(movedDestinationPath);
            if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(destination))
                return false;

            if (string.Equals(destination, root, StringComparison.Ordinal))
            {
                installPrefix = string.Empty;
                return true;
            }

            string suffix = "/" + root;
            if (destination.EndsWith(suffix, StringComparison.Ordinal))
            {
                installPrefix = destination.Substring(0, destination.Length - suffix.Length);
                return true;
            }

            return false;
        }

        private static Texture2D[] CloneTextures(Texture2D[] source)
        {
            if (source == null || source.Length == 0)
                return Array.Empty<Texture2D>();

            var clone = new Texture2D[source.Length];
            Array.Copy(source, clone, source.Length);
            return clone;
        }

        private static string[] CloneStrings(string[] source)
        {
            if (source == null || source.Length == 0)
                return Array.Empty<string>();

            var clone = new string[source.Length];
            Array.Copy(source, clone, source.Length);
            return clone;
        }

        private static string[] NormalizePresetNamesBySlot(string[] source, int slotCount)
        {
            if (slotCount <= 0)
                return Array.Empty<string>();

            var normalized = new string[slotCount];
            for (int i = 0; i < normalized.Length; i++)
            {
                string candidate = source != null && i < source.Length ? source[i] : string.Empty;
                normalized[i] = NormalizeOptionalString(candidate);
            }

            return normalized;
        }

        private static string NormalizeOptionalString(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();
        }

        private static string NormalizeInstallPath(string value)
        {
            return NormalizeSlashPath(value);
        }

        private static string NormalizeMenuPathSegment(string value)
        {
            return NormalizeOptionalString(value)
                .Replace('\\', '/')
                .Trim('/');
        }

        private static string NormalizeSlashPath(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;

            string normalized = value.Replace('\\', '/');
            var rawSegments = normalized.Split('/');
            var cleanSegments = new List<string>(rawSegments.Length);
            for (int i = 0; i < rawSegments.Length; i++)
            {
                string segment = NormalizeMenuPathSegment(rawSegments[i]);
                if (!string.IsNullOrEmpty(segment))
                    cleanSegments.Add(segment);
            }

            return cleanSegments.Count == 0 ? string.Empty : string.Join("/", cleanSegments);
        }

        private static string[] SanitizeExcludedParameterNames(string[] names)
        {
            if (names == null || names.Length == 0)
                return Array.Empty<string>();

            var sanitized = new List<string>(names.Length);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < names.Length; i++)
            {
                string candidate = names[i];
                if (string.IsNullOrWhiteSpace(candidate) || !seen.Add(candidate))
                    continue;

                sanitized.Add(candidate);
            }

            return sanitized.Count == 0 ? Array.Empty<string>() : sanitized.ToArray();
        }
    }
}
