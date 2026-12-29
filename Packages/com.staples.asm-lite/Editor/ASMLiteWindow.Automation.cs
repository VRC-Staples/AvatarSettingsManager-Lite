using System;
using System.Collections.Generic;
using System.Linq;
using ASMLite;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.PackageManager;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace ASMLite.Editor
{
    public partial class ASMLiteWindow
    {
        internal void SelectAvatarForAutomation(VRCAvatarDescriptor avatar)
        {
            _selectedAvatar = avatar;
            InvalidateCachedEditorState(resetDiscoveredParamCount: true);
            SyncPendingSlotCountFromAvatar();
        }

        internal void SetSlotCountForAutomation(int slotCount)
        {
            ValidateAutomationSlotCount(slotCount);

            var component = GetOrRefreshComponent();
            if (component)
            {
                if (component.slotCount != slotCount)
                {
                    Undo.RecordObject(component, "Change ASM-Lite Slot Count");
                    component.slotCount = slotCount;
                    EditorUtility.SetDirty(component);
                }

                _customizationDraft.SetSlotCount(slotCount);
                return;
            }

            _customizationDraft.SetSlotCount(slotCount);
        }

        internal void SetInstallPathStateForAutomation(bool useCustomInstallPath, string customInstallPath)
        {
            string normalized = useCustomInstallPath ? NormalizeInstallPath(customInstallPath) : string.Empty;
            var component = GetOrRefreshComponent();
            if (component)
            {
                SetComponentBool(component, "Toggle ASM-Lite Custom Install Path", ref component.useCustomInstallPath, useCustomInstallPath);
                SetComponentString(component, "Change ASM-Lite Install Path", ref component.customInstallPath, normalized);
            }

            _customizationDraft.SetInstallPathState(useCustomInstallPath, normalized);
        }

        internal void SetParameterBackupExclusionsForAutomation(bool enabled, IEnumerable<string> exactVisibleNames)
        {
            SetParameterBackupStateForAutomation(enabled, exactVisibleNames);
        }

        internal void SetRootNameStateForAutomation(bool enabled, string value)
        {
            string normalized = enabled ? NormalizeOptionalString(value) : string.Empty;
            if (enabled && string.IsNullOrWhiteSpace(normalized))
                throw new ArgumentException("ASM-Lite custom root name cannot be blank when custom menu naming is enabled.", nameof(value));

            var component = GetOrRefreshComponent();
            if (component)
            {
                SetComponentBool(component, "Toggle ASM-Lite Custom Menu Names", ref component.useCustomRootName, enabled);
                SetComponentRawString(component, "Change ASM-Lite Root Menu Name", ref component.customRootName, normalized);
            }

            _customizationDraft.SetRootNameState(enabled, normalized);
        }

        internal void SetPresetNameMaskForAutomation(IReadOnlyDictionary<int, string> presetNamesBySlot, bool clearExisting)
        {
            int slotCount = GetCurrentSlotCountForAutomation();
            string[] current = clearExisting
                ? new string[slotCount]
                : ResolveCurrentPresetNamesBySlot(slotCount);

            if (presetNamesBySlot != null)
            {
                foreach (var kvp in presetNamesBySlot)
                {
                    ValidateAutomationPresetSlot(kvp.Key, slotCount);
                    current[kvp.Key - 1] = NormalizeOptionalString(kvp.Value);
                }
            }

            ApplyPresetNameMaskForAutomation(current, clearExisting);
        }

        internal void SetPresetNameMaskForAutomation(string[] presetNamesBySlot, bool clearExisting)
        {
            int slotCount = GetCurrentSlotCountForAutomation();
            if (presetNamesBySlot != null && presetNamesBySlot.Length > slotCount)
                throw new ArgumentOutOfRangeException(nameof(presetNamesBySlot), presetNamesBySlot.Length, $"ASM-Lite preset name mask cannot contain more than {slotCount} slot value(s) for the current avatar.");

            string[] current = clearExisting
                ? new string[slotCount]
                : ResolveCurrentPresetNamesBySlot(slotCount);

            if (presetNamesBySlot != null)
            {
                for (int i = 0; i < presetNamesBySlot.Length; i++)
                    current[i] = NormalizeOptionalString(presetNamesBySlot[i]);
            }

            ApplyPresetNameMaskForAutomation(current, clearExisting);
        }

        internal void SetActionLabelMaskForAutomation(IReadOnlyDictionary<string, string> actionLabelsByKey, bool clearExisting)
        {
            var component = GetOrRefreshComponent();
            string save = clearExisting ? string.Empty : NormalizeOptionalString(component ? component.customSaveLabel : _pendingCustomSaveLabel);
            string load = clearExisting ? string.Empty : NormalizeOptionalString(component ? component.customLoadLabel : _pendingCustomLoadLabel);
            string clear = clearExisting ? string.Empty : NormalizeOptionalString(component ? component.customClearPresetLabel : _pendingCustomClearPresetLabel);
            string confirm = clearExisting ? string.Empty : NormalizeOptionalString(component ? component.customConfirmLabel : _pendingCustomConfirmLabel);

            if (actionLabelsByKey != null)
            {
                foreach (var kvp in actionLabelsByKey)
                {
                    switch (NormalizeActionLabelKey(kvp.Key))
                    {
                        case "save":
                            save = NormalizeOptionalString(kvp.Value);
                            break;
                        case "load":
                            load = NormalizeOptionalString(kvp.Value);
                            break;
                        case "clear":
                            clear = NormalizeOptionalString(kvp.Value);
                            break;
                        case "confirm":
                            confirm = NormalizeOptionalString(kvp.Value);
                            break;
                    }
                }
            }

            ApplyActionLabelMaskForAutomation(save, load, clear, confirm);
        }

        internal void SetActionLabelMaskForAutomation(string saveLabel, string loadLabel, string clearLabel, string confirmLabel, bool clearExisting)
        {
            var component = GetOrRefreshComponent();
            string save = clearExisting ? string.Empty : NormalizeOptionalString(component ? component.customSaveLabel : _pendingCustomSaveLabel);
            string load = clearExisting ? string.Empty : NormalizeOptionalString(component ? component.customLoadLabel : _pendingCustomLoadLabel);
            string clear = clearExisting ? string.Empty : NormalizeOptionalString(component ? component.customClearPresetLabel : _pendingCustomClearPresetLabel);
            string confirm = clearExisting ? string.Empty : NormalizeOptionalString(component ? component.customConfirmLabel : _pendingCustomConfirmLabel);

            if (saveLabel != null)
                save = NormalizeOptionalString(saveLabel);
            if (loadLabel != null)
                load = NormalizeOptionalString(loadLabel);
            if (clearLabel != null)
                clear = NormalizeOptionalString(clearLabel);
            if (confirmLabel != null)
                confirm = NormalizeOptionalString(confirmLabel);

            ApplyActionLabelMaskForAutomation(save, load, clear, confirm);
        }

        internal void SetIconModeForAutomation(string iconMode)
        {
            SetIconModeForAutomation(ParseIconModeForAutomation(iconMode, nameof(iconMode)));
        }

        internal void SetIconModeForAutomation(IconMode iconMode)
        {
            IconMode normalized = ValidateIconModeForAutomation(iconMode, nameof(iconMode));
            var component = GetOrRefreshComponent();
            if (component && component.iconMode != normalized)
            {
                Undo.RecordObject(component, "Change ASM-Lite Icon Mode");
                component.iconMode = normalized;
                EditorUtility.SetDirty(component);
            }

            _pendingIconMode = normalized;
        }

        internal void SetGearColorForAutomation(int selectedGearIndex)
        {
            ValidateGearIndexForAutomation(selectedGearIndex, nameof(selectedGearIndex));
            var component = GetOrRefreshComponent();
            if (component && component.selectedGearIndex != selectedGearIndex)
            {
                Undo.RecordObject(component, "Change ASM-Lite Gear Color");
                component.selectedGearIndex = selectedGearIndex;
                EditorUtility.SetDirty(component);
            }

            _pendingSelectedGearIndex = selectedGearIndex;
        }

        internal void SetGearColorForAutomation(string gearColor)
        {
            SetGearColorForAutomation(ParseGearColorForAutomation(gearColor, nameof(gearColor)));
        }

        internal void SetCustomIconsEnabledForAutomation(bool enabled)
        {
            int slotCount = GetCurrentSlotCountForAutomation();
            Texture2D[] normalizedIcons = enabled
                ? EnsureSizedTextureArray(ResolveCurrentSlotIconsForAutomation(slotCount), slotCount)
                : new Texture2D[slotCount];

            _customizationDraft.SetCustomIconsEnabled(enabled);
            _pendingCustomIcons = normalizedIcons;
            if (!enabled)
            {
                _pendingUseCustomRootIcon = false;
                _pendingCustomRootIcon = null;
                _pendingActionIconMode = ActionIconMode.Default;
                _pendingCustomSaveIcon = null;
                _pendingCustomLoadIcon = null;
                _pendingCustomClearIcon = null;
            }

            var component = GetOrRefreshComponent();
            if (!component)
                return;

            bool changed = component.useCustomSlotIcons != enabled
                || component.customIcons == null
                || component.customIcons.Length != normalizedIcons.Length
                || !TextureArraysEqual(component.customIcons, normalizedIcons)
                || (!enabled && (component.useCustomRootIcon
                    || component.customRootIcon != null
                    || component.actionIconMode != ActionIconMode.Default
                    || component.customSaveIcon != null
                    || component.customLoadIcon != null
                    || component.customClearIcon != null));

            if (!changed)
                return;

            Undo.RecordObject(component, enabled ? "Enable ASM-Lite Custom Icons" : "Disable ASM-Lite Custom Icons");
            component.useCustomSlotIcons = enabled;
            component.customIcons = CloneTextures(normalizedIcons);
            if (!enabled)
            {
                component.useCustomRootIcon = false;
                component.customRootIcon = null;
                component.actionIconMode = ActionIconMode.Default;
                component.customSaveIcon = null;
                component.customLoadIcon = null;
                component.customClearIcon = null;
            }
            EditorUtility.SetDirty(component);
        }

        internal void SetRootIconFixtureForAutomation(string rootIconFixtureId)
        {
            Texture2D rootIcon = ResolveOptionalIconFixtureForAutomation(
                rootIconFixtureId,
                ASMLiteIconFixtureKind.Root,
                nameof(rootIconFixtureId));

            if (rootIcon != null)
                SetCustomIconsEnabledForAutomation(true);

            _customizationDraft.SetRootIcon(rootIcon);

            var component = GetOrRefreshComponent();
            if (!component)
                return;

            bool changed = component.useCustomRootIcon != (rootIcon != null) || component.customRootIcon != rootIcon;
            if (!changed)
                return;

            Undo.RecordObject(component, "Set ASM-Lite Root Icon Fixture");
            component.useCustomRootIcon = rootIcon != null;
            component.customRootIcon = rootIcon;
            EditorUtility.SetDirty(component);
        }

        internal void SetSlotIconMaskForAutomation(string[] slotIconFixtureIds)
        {
            int slotCount = GetCurrentSlotCountForAutomation();
            if (slotIconFixtureIds != null && slotIconFixtureIds.Length != slotCount)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(slotIconFixtureIds),
                    slotIconFixtureIds.Length,
                    $"ASM-Lite slot icon fixture mask must contain exactly {slotCount} slot value(s) for the current avatar.");
            }

            string[] normalizedIds = slotIconFixtureIds ?? new string[slotCount];
            Texture2D[] slotIcons = ResolveSlotIconFixturesForAutomation(normalizedIds, slotCount);

            SetCustomIconsEnabledForAutomation(true);
            _customizationDraft.SetSlotIcons(slotIcons);

            var component = GetOrRefreshComponent();
            if (!component)
                return;

            if (component.customIcons != null
                && component.customIcons.Length == slotIcons.Length
                && TextureArraysEqual(component.customIcons, slotIcons)
                && component.useCustomSlotIcons)
            {
                return;
            }

            Undo.RecordObject(component, "Set ASM-Lite Slot Icon Fixtures");
            component.useCustomSlotIcons = true;
            component.customIcons = CloneTextures(slotIcons);
            EditorUtility.SetDirty(component);
        }

        internal void SetSlotIconMaskForAutomation(IReadOnlyDictionary<int, string> slotIconFixtureIdsBySlot, bool clearExisting)
        {
            int slotCount = GetCurrentSlotCountForAutomation();
            string[] current = clearExisting
                ? new string[slotCount]
                : ResolveCurrentSlotIconFixtureIdsForAutomation(slotCount);

            if (slotIconFixtureIdsBySlot != null)
            {
                foreach (var kvp in slotIconFixtureIdsBySlot)
                {
                    ValidateAutomationPresetSlot(kvp.Key, slotCount);
                    current[kvp.Key - 1] = NormalizeOptionalString(kvp.Value);
                }
            }

            SetSlotIconMaskForAutomation(current);
        }

        internal void SetActionIconMaskForAutomation(string saveIconFixtureId, string loadIconFixtureId, string clearIconFixtureId)
        {
            Texture2D saveIcon = ResolveOptionalActionIconFixtureForAutomation(saveIconFixtureId, "save", nameof(saveIconFixtureId));
            Texture2D loadIcon = ResolveOptionalActionIconFixtureForAutomation(loadIconFixtureId, "load", nameof(loadIconFixtureId));
            Texture2D clearIcon = ResolveOptionalActionIconFixtureForAutomation(clearIconFixtureId, "clear", nameof(clearIconFixtureId));
            ApplyActionIconMaskForAutomation(saveIcon, loadIcon, clearIcon);
        }

        internal void SetActionIconMaskForAutomation(IReadOnlyDictionary<string, string> actionIconFixtureIdsByKey, bool clearExisting)
        {
            string save = clearExisting ? string.Empty : ResolveCurrentActionIconFixtureIdForAutomation("save");
            string load = clearExisting ? string.Empty : ResolveCurrentActionIconFixtureIdForAutomation("load");
            string clear = clearExisting ? string.Empty : ResolveCurrentActionIconFixtureIdForAutomation("clear");

            if (actionIconFixtureIdsByKey != null)
            {
                foreach (var kvp in actionIconFixtureIdsByKey)
                {
                    switch (NormalizeActionIconKey(kvp.Key))
                    {
                        case "save":
                            save = NormalizeOptionalString(kvp.Value);
                            break;
                        case "load":
                            load = NormalizeOptionalString(kvp.Value);
                            break;
                        case "clear":
                            clear = NormalizeOptionalString(kvp.Value);
                            break;
                    }
                }
            }

            SetActionIconMaskForAutomation(save, load, clear);
        }

        internal void SetIconFixturesForAutomation(
            string rootIconFixtureId,
            string[] slotIconFixtureIds,
            string saveIconFixtureId,
            string loadIconFixtureId,
            string clearIconFixtureId)
        {
            int slotCount = GetCurrentSlotCountForAutomation();
            if (slotIconFixtureIds != null && slotIconFixtureIds.Length != slotCount)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(slotIconFixtureIds),
                    slotIconFixtureIds.Length,
                    $"ASM-Lite slot icon fixture mask must contain exactly {slotCount} slot value(s) for the current avatar.");
            }

            Texture2D rootIcon = ResolveOptionalIconFixtureForAutomation(
                rootIconFixtureId,
                ASMLiteIconFixtureKind.Root,
                nameof(rootIconFixtureId));
            Texture2D[] slotIcons = ResolveSlotIconFixturesForAutomation(slotIconFixtureIds ?? new string[slotCount], slotCount);
            Texture2D saveIcon = ResolveOptionalActionIconFixtureForAutomation(saveIconFixtureId, "save", nameof(saveIconFixtureId));
            Texture2D loadIcon = ResolveOptionalActionIconFixtureForAutomation(loadIconFixtureId, "load", nameof(loadIconFixtureId));
            Texture2D clearIcon = ResolveOptionalActionIconFixtureForAutomation(clearIconFixtureId, "clear", nameof(clearIconFixtureId));
            ActionIconMode actionIconMode = saveIcon != null || loadIcon != null || clearIcon != null
                ? ActionIconMode.Custom
                : ActionIconMode.Default;

            _customizationDraft.SetIconFixtureTextures(rootIcon, slotIcons, saveIcon, loadIcon, clearIcon);

            var component = GetOrRefreshComponent();
            if (!component)
                return;

            Undo.RecordObject(component, "Set ASM-Lite Icon Fixtures");
            component.useCustomSlotIcons = true;
            component.customIcons = CloneTextures(slotIcons);
            component.useCustomRootIcon = rootIcon != null;
            component.customRootIcon = rootIcon;
            component.actionIconMode = actionIconMode;
            component.customSaveIcon = saveIcon;
            component.customLoadIcon = loadIcon;
            component.customClearIcon = clearIcon;
            EditorUtility.SetDirty(component);
        }

        private static IconMode ParseIconModeForAutomation(string iconMode, string fieldName)
        {
            string normalized = NormalizeOptionalString(iconMode).Replace("-", string.Empty).Replace("_", string.Empty).ToLowerInvariant();
            switch (normalized)
            {
                case "multicolor":
                case "multi":
                    return IconMode.MultiColor;
                case "samecolor":
                case "same":
                    return IconMode.SameColor;
                default:
                    throw new ArgumentException("ASM-Lite icon mode must be one of: multiColor, sameColor.", fieldName);
            }
        }

        private static IconMode ValidateIconModeForAutomation(IconMode iconMode, string fieldName)
        {
            switch (iconMode)
            {
                case IconMode.MultiColor:
                case IconMode.SameColor:
                    return iconMode;
                default:
                    throw new ArgumentOutOfRangeException(fieldName, iconMode, "ASM-Lite icon mode must be MultiColor or SameColor for automation. Use SetCustomIconsEnabledForAutomation for custom icon overrides.");
            }
        }

        private static int ParseGearColorForAutomation(string gearColor, string fieldName)
        {
            string normalized = NormalizeOptionalString(gearColor).Replace("-", string.Empty).Replace("_", string.Empty).Replace(" ", string.Empty).ToLowerInvariant();
            for (int index = 0; index < GearColorNames.Length; index++)
            {
                if (string.Equals(GearColorNames[index].ToLowerInvariant(), normalized, StringComparison.Ordinal))
                    return index;
            }

            throw new ArgumentException($"ASM-Lite gear color must be one of: {string.Join(", ", GearColorNames)}.", fieldName);
        }

        private static void ValidateGearIndexForAutomation(int selectedGearIndex, string fieldName)
        {
            if (selectedGearIndex < 0 || selectedGearIndex >= GearColorNames.Length)
            {
                throw new ArgumentOutOfRangeException(
                    fieldName,
                    selectedGearIndex,
                    $"ASM-Lite gear color index must be between 0 and {GearColorNames.Length - 1}.");
            }
        }

        private static Texture2D[] EnsureSizedTextureArray(Texture2D[] source, int size)
        {
            if (size <= 0)
                return Array.Empty<Texture2D>();

            var resized = new Texture2D[size];
            if (source != null)
                Array.Copy(source, resized, Mathf.Min(source.Length, size));
            return resized;
        }

        private static bool TextureArraysEqual(Texture2D[] left, Texture2D[] right)
        {
            left = left ?? Array.Empty<Texture2D>();
            right = right ?? Array.Empty<Texture2D>();
            if (left.Length != right.Length)
                return false;

            for (int index = 0; index < left.Length; index++)
            {
                if (left[index] != right[index])
                    return false;
            }

            return true;
        }

        private Texture2D[] ResolveCurrentSlotIconsForAutomation(int slotCount)
        {
            var component = GetOrRefreshComponent();
            return EnsureSizedTextureArray(component ? component.customIcons : _pendingCustomIcons, slotCount);
        }

        private string[] ResolveCurrentSlotIconFixtureIdsForAutomation(int slotCount)
        {
            var component = GetOrRefreshComponent();
            return NormalizeSlotIconFixtureIdsForAutomationSnapshot(component ? component.customIcons : _pendingCustomIcons, slotCount);
        }

        private string ResolveCurrentActionIconFixtureIdForAutomation(string actionName)
        {
            var component = GetOrRefreshComponent();
            bool useCustomSlotIcons = component ? component.useCustomSlotIcons : _pendingUseCustomSlotIcons;
            ActionIconMode actionIconMode = component ? component.actionIconMode : _pendingActionIconMode;
            if (!useCustomSlotIcons || actionIconMode != ActionIconMode.Custom)
                return string.Empty;

            switch (actionName)
            {
                case "save":
                    return ASMLiteIconFixtureRegistry.GetFixtureIdOrEmpty(component ? component.customSaveIcon : _pendingCustomSaveIcon);
                case "load":
                    return ASMLiteIconFixtureRegistry.GetFixtureIdOrEmpty(component ? component.customLoadIcon : _pendingCustomLoadIcon);
                case "clear":
                    return ASMLiteIconFixtureRegistry.GetFixtureIdOrEmpty(component ? component.customClearIcon : _pendingCustomClearIcon);
                default:
                    return string.Empty;
            }
        }

        private static Texture2D[] ResolveSlotIconFixturesForAutomation(string[] fixtureIds, int slotCount)
        {
            var icons = new Texture2D[slotCount];
            for (int index = 0; index < slotCount; index++)
            {
                icons[index] = ResolveOptionalIconFixtureForAutomation(
                    fixtureIds[index],
                    ASMLiteIconFixtureKind.Slot,
                    $"slotIconFixtureIds[{index}]");
            }
            return icons;
        }

        private static Texture2D ResolveOptionalActionIconFixtureForAutomation(string fixtureId, string actionName, string fieldName)
        {
            return ResolveOptionalIconFixtureForAutomation(
                fixtureId,
                ASMLiteIconFixtureKind.Action,
                fieldName,
                actionName);
        }

        private static Texture2D ResolveOptionalIconFixtureForAutomation(
            string fixtureId,
            ASMLiteIconFixtureKind expectedKind,
            string fieldName,
            string expectedActionName = "")
        {
            if (string.IsNullOrWhiteSpace(fixtureId))
                return null;

            if (!ASMLiteIconFixtureRegistry.TryResolveFixture(fixtureId, out var fixture))
            {
                throw new ArgumentException(
                    $"Unknown ASM-Lite icon fixture ID '{NormalizeOptionalString(fixtureId)}' for field '{fieldName}'. Use a stable ASMLiteIconFixtureRegistry ID.",
                    fieldName);
            }

            if (fixture.Kind != expectedKind)
            {
                throw new ArgumentException(
                    $"ASM-Lite icon fixture field '{fieldName}' expects a {expectedKind} fixture ID but received {fixture.Kind} fixture '{fixture.Id}'.",
                    fieldName);
            }

            if (!string.IsNullOrEmpty(expectedActionName) && !string.Equals(fixture.ActionName, expectedActionName, StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    $"ASM-Lite action icon fixture field '{fieldName}' expects the '{expectedActionName}' action fixture but received '{fixture.Id}'.",
                    fieldName);
            }

            return ASMLiteIconFixtureRegistry.ResolveTexture(fixture.Id);
        }

        private static string NormalizeActionIconKey(string key)
        {
            string normalized = NormalizeOptionalString(key).Replace("-", string.Empty).Replace("_", string.Empty).ToLowerInvariant();
            switch (normalized)
            {
                case "save":
                    return "save";
                case "load":
                    return "load";
                case "clear":
                case "clearpreset":
                    return "clear";
                default:
                    throw new ArgumentException($"Unsupported ASM-Lite action icon key '{key}'. Expected one of: save, load, clear.", nameof(key));
            }
        }

        private void ApplyActionIconMaskForAutomation(Texture2D saveIcon, Texture2D loadIcon, Texture2D clearIcon)
        {
            bool hasCustomActionIcon = saveIcon != null || loadIcon != null || clearIcon != null;
            if (hasCustomActionIcon)
                SetCustomIconsEnabledForAutomation(true);

            ActionIconMode actionIconMode = hasCustomActionIcon ? ActionIconMode.Custom : ActionIconMode.Default;
            _customizationDraft.SetActionIcons(saveIcon, loadIcon, clearIcon);

            var component = GetOrRefreshComponent();
            if (!component)
                return;

            bool changed = component.actionIconMode != actionIconMode
                || component.customSaveIcon != saveIcon
                || component.customLoadIcon != loadIcon
                || component.customClearIcon != clearIcon;
            if (!changed)
                return;

            Undo.RecordObject(component, "Set ASM-Lite Action Icon Fixtures");
            component.actionIconMode = actionIconMode;
            component.customSaveIcon = saveIcon;
            component.customLoadIcon = loadIcon;
            component.customClearIcon = clearIcon;
            EditorUtility.SetDirty(component);
        }

        internal void SelectInstallPathForAutomation(string selectedPath)
        {
            ApplyInstallPathSelection(GetOrRefreshComponent(), selectedPath);
        }

        internal string[] GetVisibleParameterBackupOptionsForAutomation()
        {
            EnsureCachedParameterDiscovery();
            var names = new List<string>();
            CollectParameterTreeNames(_cachedParamTree, names);
            return ASMLiteParameterBackupPresetResolver.SortVisibleNames(names.Intersect(_cachedParamList, StringComparer.Ordinal));
        }

        private static void CollectParameterTreeNames(ParamTreeNode node, List<string> names)
        {
            if (node.IsParam)
                names.Add(node.ParamName);
            foreach (var child in node.Children)
                CollectParameterTreeNames(child, names);
        }

        internal string[] GetVisibleInstallPathOptionsForAutomation()
        {
            var paths = new List<string>();
            CollectTreePaths(GetCachedInstallPathTree(), paths);
            return paths.Where(path => !string.IsNullOrEmpty(path))
                .Distinct(StringComparer.Ordinal).OrderBy(path => path, StringComparer.Ordinal).ToArray();
        }

        internal static string[] NormalizeParameterBackupOptionNamesForAutomation(IEnumerable<string> names)
        {
            return ASMLiteParameterBackupPresetResolver.SortVisibleNames(names);
        }

        internal string[] GetParameterBackupPresetIdsForAutomation()
        {
            return ASMLiteParameterBackupPresetResolver.StablePresetIds;
        }

        internal void SetParameterBackupStateForAutomation(bool useParameterExclusions)
        {
            ApplyParameterBackupStateForAutomation(
                useParameterExclusions,
                ResolveCurrentExcludedParameterNamesForAutomation(useParameterExclusions));
        }

        internal void SetParameterBackupStateForAutomation(bool useParameterExclusions, string presetId)
        {
            if (!useParameterExclusions)
            {
                ApplyParameterBackupStateForAutomation(false, Array.Empty<string>());
                return;
            }

            SetParameterBackupPresetForAutomation(presetId);
        }

        internal void SetParameterBackupStateForAutomation(bool useParameterExclusions, IEnumerable<string> exactExcludedParameterNames)
        {
            if (!useParameterExclusions)
            {
                ApplyParameterBackupStateForAutomation(false, Array.Empty<string>());
                return;
            }

            SetParameterBackupExclusionsForAutomation(exactExcludedParameterNames);
        }

        internal void SetParameterBackupPresetForAutomation(string presetId)
        {
            string[] excluded = ASMLiteParameterBackupPresetResolver.ResolvePresetExcludedNames(
                presetId,
                GetVisibleParameterBackupOptionsForAutomation());
            ApplyParameterBackupStateForAutomation(true, excluded);
        }

        internal void SetParameterBackupExclusionsForAutomation(IEnumerable<string> exactExcludedParameterNames)
        {
            string[] excluded = ASMLiteParameterBackupPresetResolver.ResolveExactExcludedNames(
                exactExcludedParameterNames,
                GetVisibleParameterBackupOptionsForAutomation());
            ApplyParameterBackupStateForAutomation(true, excluded);
        }

        private string[] ResolveCurrentExcludedParameterNamesForAutomation(bool useParameterExclusions)
        {
            if (!useParameterExclusions)
                return Array.Empty<string>();

            var component = GetOrRefreshComponent();
            return component ? component.excludedParameterNames : _pendingExcludedParameterNames;
        }

        private void ApplyParameterBackupStateForAutomation(bool useParameterExclusions, string[] excludedParameterNames)
        {
            _customizationDraft.SetParameterExclusions(useParameterExclusions, excludedParameterNames);

            var component = GetOrRefreshComponent();
            if (component)
            {
                SetComponentBool(
                    component,
                    "Toggle ASM-Lite Parameter Backup Customization",
                    ref component.useParameterExclusions,
                    useParameterExclusions);
                SetComponentExcludedNames(
                    component,
                    "Change ASM-Lite Parameter Backup",
                    _pendingExcludedParameterNames);
            }

            _cachedParamList = null;
            _cachedParamTree = null;
        }

        internal CustomizationAutomationSnapshot GetPendingCustomizationSnapshotForAutomation()
        {
            var component = GetOrRefreshComponent();
            return CreateCustomizationAutomationSnapshot(component, CapturePendingCustomizationSnapshot());
        }

        internal CustomizationAutomationSnapshot GetAttachedCustomizationSnapshotForAutomation()
        {
            var component = GetOrRefreshComponent();
            var customization = component
                ? ASMLiteCustomizationDraft.CaptureFromComponent(component).ToComponentSnapshot()
                : default;
            return CreateCustomizationAutomationSnapshot(component, customization);
        }

        internal PendingCustomizationSnapshot GetPendingCustomizationSnapshotForTesting()
        {
            return _customizationDraft.ToPendingSnapshot(_selectedAvatar);
        }

        private static void ValidateAutomationSlotCount(int slotCount)
        {
            if (slotCount < 1 || slotCount > 8)
                throw new ArgumentOutOfRangeException(nameof(slotCount), slotCount, "ASM-Lite slot count must be between 1 and 8.");
        }

        private int GetCurrentSlotCountForAutomation()
        {
            var component = GetOrRefreshComponent();
            int slotCount = component ? component.slotCount : _pendingSlotCount;
            ValidateAutomationSlotCount(slotCount);
            return slotCount;
        }

        private void ValidateAutomationPresetSlot(int slot, int slotCount)
        {
            if (slot < 1 || slot > slotCount)
                throw new ArgumentOutOfRangeException(nameof(slot), slot, $"ASM-Lite preset name slot must be between 1 and the current slot count ({slotCount}).");
        }

        private string[] ResolveCurrentPresetNamesBySlot(int slotCount)
        {
            var component = GetOrRefreshComponent();
            return NormalizePresetNamesBySlot(component ? component.customPresetNames : _pendingCustomPresetNames, slotCount);
        }

        private void ApplyPresetNameMaskForAutomation(string[] presetNamesBySlot, bool clearExisting)
        {
            int slotCount = GetCurrentSlotCountForAutomation();
            string[] normalized = NormalizePresetNamesBySlot(presetNamesBySlot, slotCount);
            var component = GetOrRefreshComponent();
            if (component)
            {
                SetComponentStringArray(component, "Change ASM-Lite Preset Names", ref component.customPresetNames, normalized);
                if (clearExisting)
                    SetComponentRawString(component, "Clear ASM-Lite Legacy Preset Name Format", ref component.customPresetNameFormat, string.Empty);
            }

            _customizationDraft.SetPresetNames(normalized, clearExisting);
        }

        private static string NormalizeActionLabelKey(string key)
        {
            string normalized = NormalizeOptionalString(key).Replace("-", string.Empty).Replace("_", string.Empty).ToLowerInvariant();
            switch (normalized)
            {
                case "save":
                    return "save";
                case "load":
                    return "load";
                case "clear":
                case "clearpreset":
                    return "clear";
                case "confirm":
                    return "confirm";
                default:
                    throw new ArgumentException($"Unsupported ASM-Lite action label key '{key}'. Expected one of: save, load, clear, confirm.", nameof(key));
            }
        }

        private void ApplyActionLabelMaskForAutomation(string saveLabel, string loadLabel, string clearLabel, string confirmLabel)
        {
            string save = NormalizeOptionalString(saveLabel);
            string load = NormalizeOptionalString(loadLabel);
            string clear = NormalizeOptionalString(clearLabel);
            string confirm = NormalizeOptionalString(confirmLabel);

            var component = GetOrRefreshComponent();
            if (component)
            {
                SetComponentRawString(component, "Change ASM-Lite Save Label", ref component.customSaveLabel, save);
                SetComponentRawString(component, "Change ASM-Lite Load Label", ref component.customLoadLabel, load);
                SetComponentRawString(component, "Change ASM-Lite Clear Preset Label", ref component.customClearPresetLabel, clear);
                SetComponentRawString(component, "Change ASM-Lite Confirm Label", ref component.customConfirmLabel, confirm);
            }

            _customizationDraft.SetActionLabels(save, load, clear, confirm);
        }

        private CustomizationAutomationSnapshot CreateCustomizationAutomationSnapshot(
            ASMLiteComponent component,
            ASMLiteMigrationContinuityService.ComponentCustomizationSnapshot customization)
        {
            var toolState = GetOrRefreshToolState(component);
            var actionHierarchy = BuildActionHierarchyContract(toolState, component != null, _showAdvancedActions, GetParameterBudget(component));
            return ASMLiteCustomizationDraft.CreateAutomationSnapshot(
                _selectedAvatar,
                component,
                customization,
                toolState,
                actionHierarchy);
        }

        internal void AddPrefabForAutomation()
        {
            try
            {
                AddPrefabToAvatar(showDialogs: false);
            }
            finally
            {
                RestoreAvatarSelectionForAutomation();
            }
        }

        private void RestoreAvatarSelectionForAutomation()
        {
            if (_selectedAvatar == null || _selectedAvatar.gameObject == null)
                return;

            Selection.activeGameObject = _selectedAvatar.gameObject;
        }

        internal void RebuildForAutomation()
        {
            var component = GetOrRefreshComponent();
            if (component != null)
                BakeAssets(component, showDialogs: false);
        }

        internal void VendorizeForAutomation()
        {
            var component = GetOrRefreshComponent();
            if (component != null)
                VendorizeAsmLite(component, requireConfirmation: false, showDialogs: false);
        }

        internal bool DetachForAutomation()
        {
            var component = GetOrRefreshComponent();
            return component != null && DetachAsmLite(component, vendorizeToAssets: false, requireConfirmation: false, showDialogs: false);
        }

        internal static bool TryRetargetLiveFullControllerGeneratedAssetsForTesting(ASMLiteComponent component, string generatedDir)
        {
            return TryRetargetLiveFullControllerGeneratedAssets(component, generatedDir);
        }

        internal void RemovePrefabForAutomation()
        {
            var component = GetOrRefreshComponent();
            if (component != null)
                RemovePrefab(component);
        }

        internal void ReturnToPackageManagedForAutomation()
        {
            ReturnToPackageManaged(showDialogs: false);
        }
    }
}
