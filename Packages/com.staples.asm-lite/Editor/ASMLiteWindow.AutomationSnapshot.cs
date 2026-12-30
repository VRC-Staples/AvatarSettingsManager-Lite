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
        internal struct PendingCustomizationSnapshot
        {
            public PendingCustomizationSnapshot(
                VRCAvatarDescriptor selectedAvatar,
                bool useCustomRootIcon,
                bool useCustomRootName,
                string customRootName,
                string[] presetNamesBySlot,
                string saveLabel,
                string loadLabel,
                string clearLabel,
                string confirmLabel,
                bool useCustomInstallPath,
                string customInstallPath,
                bool useParameterExclusions,
                string[] excludedParameterNames,
                Texture2D[] customIcons,
                bool useVendorizedGeneratedAssets,
                string vendorizedGeneratedAssetsPath)
            {
                SelectedAvatar = selectedAvatar;
                UseCustomRootIcon = useCustomRootIcon;
                UseCustomRootName = useCustomRootName;
                CustomRootName = NormalizeOptionalString(customRootName);
                PresetNamesBySlot = NormalizePresetNamesBySlot(presetNamesBySlot, ResolveSnapshotSlotCount(presetNamesBySlot));
                SaveLabel = NormalizeOptionalString(saveLabel);
                LoadLabel = NormalizeOptionalString(loadLabel);
                ClearLabel = NormalizeOptionalString(clearLabel);
                ConfirmLabel = NormalizeOptionalString(confirmLabel);
                UseCustomInstallPath = useCustomInstallPath;
                CustomInstallPath = customInstallPath ?? string.Empty;
                UseParameterExclusions = useParameterExclusions;
                ExcludedParameterNames = ASMLiteCustomizationDraft.SanitizeExcludedParameterNames(excludedParameterNames);
                CustomIcons = customIcons ?? Array.Empty<Texture2D>();
                UseVendorizedGeneratedAssets = useVendorizedGeneratedAssets;
                VendorizedGeneratedAssetsPath = vendorizedGeneratedAssetsPath ?? string.Empty;
            }

            public VRCAvatarDescriptor SelectedAvatar { get; }
            public bool UseCustomRootIcon { get; }
            public bool UseCustomRootName { get; }
            public string CustomRootName { get; }
            public string[] PresetNamesBySlot { get; }
            public string SaveLabel { get; }
            public string LoadLabel { get; }
            public string ClearLabel { get; }
            public string ConfirmLabel { get; }
            public bool UseCustomInstallPath { get; }
            public string CustomInstallPath { get; }
            public bool UseParameterExclusions { get; }
            public string[] ExcludedParameterNames { get; }
            public Texture2D[] CustomIcons { get; }
            public bool UseVendorizedGeneratedAssets { get; }
            public string VendorizedGeneratedAssetsPath { get; }
        }

        private static string FormatIconModeForAutomationSnapshot(IconMode iconMode)
        {
            switch (iconMode)
            {
                case ASMLite.IconMode.SameColor:
                    return "sameColor";
                case ASMLite.IconMode.MultiColor:
                case ASMLite.IconMode.Custom:
                default:
                    return "multiColor";
            }
        }

        private static string FormatActionIconModeForAutomationSnapshot(ActionIconMode actionIconMode)
        {
            return actionIconMode == ASMLite.ActionIconMode.Custom ? "custom" : "default";
        }

        private static int NormalizeGearIndexForAutomation(int selectedGearIndex)
        {
            return selectedGearIndex >= 0 && selectedGearIndex < GearColorNames.Length ? selectedGearIndex : 0;
        }

        private static string FormatGearColorForAutomationSnapshot(int selectedGearIndex)
        {
            int normalized = NormalizeGearIndexForAutomation(selectedGearIndex);
            return GearColorNames[normalized].ToLowerInvariant();
        }

        private static string[] EmptyFixtureIdsBySlot(int slotCount)
        {
            int normalizedSlotCount = Mathf.Max(0, slotCount);
            var fixtureIds = new string[normalizedSlotCount];
            for (int index = 0; index < normalizedSlotCount; index++)
                fixtureIds[index] = string.Empty;
            return fixtureIds;
        }

        private static string[] NormalizeSlotIconFixtureIdsForAutomationSnapshot(Texture2D[] textures, int slotCount)
        {
            int normalizedSlotCount = Mathf.Max(0, slotCount);
            var fixtureIds = new string[normalizedSlotCount];
            textures = textures ?? Array.Empty<Texture2D>();
            int copyCount = Mathf.Min(textures.Length, normalizedSlotCount);
            for (int index = 0; index < copyCount; index++)
                fixtureIds[index] = ASMLiteIconFixtureRegistry.GetFixtureIdOrEmpty(textures[index]);
            return fixtureIds;
        }

        internal readonly struct CustomizationAutomationSnapshot
        {
            internal CustomizationAutomationSnapshot(
                VRCAvatarDescriptor selectedAvatar,
                ASMLiteComponent component,
                ASMLiteMigrationContinuityService.ComponentCustomizationSnapshot customization,
                ASMLiteInstallationState toolState,
                AsmLiteActionHierarchy actionHierarchy)
            {
                SelectedAvatar = selectedAvatar;
                Component = component;
                Customization = customization;
                ComponentCustomization = customization;
                ToolState = toolState;
                SlotCount = customization.SlotCount;
                IconMode = FormatIconModeForAutomationSnapshot(customization.IconMode);
                SelectedGearIndex = NormalizeGearIndexForAutomation(customization.SelectedGearIndex);
                GearColor = FormatGearColorForAutomationSnapshot(SelectedGearIndex);
                UseCustomSlotIcons = customization.UseCustomSlotIcons;
                UseCustomRootName = customization.UseCustomRootName;
                CustomRootName = NormalizeOptionalString(customization.CustomRootName);
                PresetNamesBySlot = NormalizePresetNamesBySlot(customization.CustomPresetNames, customization.SlotCount);
                SaveLabel = NormalizeOptionalString(customization.CustomSaveLabel);
                LoadLabel = NormalizeOptionalString(customization.CustomLoadLabel);
                ClearLabel = NormalizeOptionalString(customization.CustomClearPresetLabel);
                ConfirmLabel = NormalizeOptionalString(customization.CustomConfirmLabel);
                UseCustomInstallPath = customization.UseCustomInstallPath;
                CustomInstallPath = customization.CustomInstallPath ?? string.Empty;
                NormalizedEffectivePath = ASMLiteFullControllerInstallPathHelper.ResolveEffectivePrefix(
                    customization.UseCustomInstallPath,
                    customization.CustomInstallPath);
                UseParameterExclusions = customization.UseParameterExclusions;
                ExcludedParameterNames = ASMLiteCustomizationDraft.SanitizeExcludedParameterNames(customization.ExcludedParameterNames);
                ActionIconMode = FormatActionIconModeForAutomationSnapshot(customization.UseCustomSlotIcons ? customization.ActionIconMode : ASMLite.ActionIconMode.Default);
                RootIconFixtureId = customization.UseCustomSlotIcons ? ASMLiteIconFixtureRegistry.GetFixtureIdOrEmpty(customization.CustomRootIcon) : string.Empty;
                SlotIconFixtureIdsBySlot = customization.UseCustomSlotIcons
                    ? NormalizeSlotIconFixtureIdsForAutomationSnapshot(customization.CustomIcons, customization.SlotCount)
                    : EmptyFixtureIdsBySlot(customization.SlotCount);
                SaveIconFixtureId = customization.UseCustomSlotIcons && customization.ActionIconMode == ASMLite.ActionIconMode.Custom ? ASMLiteIconFixtureRegistry.GetFixtureIdOrEmpty(customization.CustomSaveIcon) : string.Empty;
                LoadIconFixtureId = customization.UseCustomSlotIcons && customization.ActionIconMode == ASMLite.ActionIconMode.Custom ? ASMLiteIconFixtureRegistry.GetFixtureIdOrEmpty(customization.CustomLoadIcon) : string.Empty;
                ClearIconFixtureId = customization.UseCustomSlotIcons && customization.ActionIconMode == ASMLite.ActionIconMode.Custom ? ASMLiteIconFixtureRegistry.GetFixtureIdOrEmpty(customization.CustomClearIcon) : string.Empty;
                CustomRootIconFixtureId = RootIconFixtureId;
                CustomSlotIconFixtureIds = (string[])SlotIconFixtureIdsBySlot.Clone();
                CustomSaveIconFixtureId = SaveIconFixtureId;
                CustomLoadIconFixtureId = LoadIconFixtureId;
                CustomClearIconFixtureId = ClearIconFixtureId;
                HasAttachedComponent = component != null;
                ActionDescriptors = (AsmLiteWindowActionDescriptor[])actionHierarchy.Descriptors.Clone();
                PrimaryActionDescriptors = (AsmLiteWindowActionDescriptor[])actionHierarchy.PrimaryDescriptors.Clone();
                AdvancedActionDescriptors = (AsmLiteWindowActionDescriptor[])actionHierarchy.AdvancedDescriptors.Clone();
                HasPrimaryAction = PrimaryActionDescriptors.Length > 0;
                PrimaryActionDescriptor = HasPrimaryAction ? PrimaryActionDescriptors[0] : default;
                PrimaryAction = HasPrimaryAction ? PrimaryActionDescriptor.Action : default;
                PrimaryActions = (AsmLiteWindowAction[])actionHierarchy.PrimaryActions.Clone();
                AdvancedActions = (AsmLiteWindowAction[])actionHierarchy.AdvancedActions.Clone();
            }

            public VRCAvatarDescriptor SelectedAvatar { get; }
            public ASMLiteComponent Component { get; }
            public ASMLiteMigrationContinuityService.ComponentCustomizationSnapshot Customization { get; }
            public ASMLiteMigrationContinuityService.ComponentCustomizationSnapshot ComponentCustomization { get; }
            public ASMLiteInstallationState ToolState { get; }
            public int SlotCount { get; }
            public string IconMode { get; }
            public int SelectedGearIndex { get; }
            public string GearColor { get; }
            public bool UseCustomSlotIcons { get; }
            public string iconMode => IconMode;
            public int selectedGearIndex => SelectedGearIndex;
            public string gearColor => GearColor;
            public bool useCustomSlotIcons => UseCustomSlotIcons;
            public bool UseCustomRootName { get; }
            public string CustomRootName { get; }
            public string[] PresetNamesBySlot { get; }
            public string SaveLabel { get; }
            public string LoadLabel { get; }
            public string ClearLabel { get; }
            public string ConfirmLabel { get; }
            public bool UseCustomInstallPath { get; }
            public string CustomInstallPath { get; }
            public string NormalizedEffectivePath { get; }
            public string EffectiveInstallPath => NormalizedEffectivePath;
            public bool UseParameterExclusions { get; }
            public string[] ExcludedParameterNames { get; }
            public bool useParameterExclusions => UseParameterExclusions;
            public string[] excludedParameterNames => ExcludedParameterNames;
            public string ActionIconMode { get; }
            public string RootIconFixtureId { get; }
            public string[] SlotIconFixtureIdsBySlot { get; }
            public string SaveIconFixtureId { get; }
            public string LoadIconFixtureId { get; }
            public string ClearIconFixtureId { get; }
            public string actionIconMode => ActionIconMode;
            public string rootIconFixtureId => RootIconFixtureId;
            public string[] slotIconFixtureIdsBySlot => SlotIconFixtureIdsBySlot;
            public string saveIconFixtureId => SaveIconFixtureId;
            public string loadIconFixtureId => LoadIconFixtureId;
            public string clearIconFixtureId => ClearIconFixtureId;
            public string CustomRootIconFixtureId { get; }
            public string[] CustomSlotIconFixtureIds { get; }
            public string CustomSaveIconFixtureId { get; }
            public string CustomLoadIconFixtureId { get; }
            public string CustomClearIconFixtureId { get; }
            public bool HasAttachedComponent { get; }
            public bool HasComponent => HasAttachedComponent;
            public bool HasPrimaryAction { get; }
            public AsmLiteWindowActionDescriptor[] ActionDescriptors { get; }
            public AsmLiteWindowActionDescriptor[] PrimaryActionDescriptors { get; }
            public AsmLiteWindowActionDescriptor[] AdvancedActionDescriptors { get; }
            public AsmLiteWindowActionDescriptor PrimaryActionDescriptor { get; }
            public AsmLiteWindowAction PrimaryAction { get; }
            public AsmLiteWindowAction[] PrimaryActions { get; }
            public AsmLiteWindowAction[] AdvancedActions { get; }
        }
    }
}
