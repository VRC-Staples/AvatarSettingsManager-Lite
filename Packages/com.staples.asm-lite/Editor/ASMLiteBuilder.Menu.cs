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
        /// <summary>
        /// Generates the nested VRCExpressionsMenu tree at build time.
        ///
        /// Uses one shared Int control parameter (ASMLite_Ctrl):
        /// Save=(slot-1)*3+1, Load=(slot-1)*3+2, Clear=(slot-1)*3+3.
        ///
        /// Menu hierarchy:
        ///   root
        ///     └─ ASM-Lite  (SubMenu → presetsMenu)
        ///          └─ Preset N  (SubMenu → slotMenu)
        ///               ├─ Save   (SubMenu → confirmMenu)
        ///               │    └─ Confirm  (Button trigger)
        ///               ├─ Load   (Button trigger)
        ///               └─ Clear Preset  (SubMenu → resetConfirmMenu)
        ///                    └─ Confirm  (Button trigger)
        ///
        /// Asset operations are batched with StartAssetEditing/StopAssetEditing (in a
        /// try/finally) so Unity imports all created assets in one pass rather than
        /// triggering an import cycle per CreateAsset call. In-memory ScriptableObject
        /// references are used throughout: no LoadAssetAtPath reload after CreateAsset.
        /// </summary>
        private static void PopulateExpressionMenu(ASMLiteComponent component, string generatedDir,
            ASMLiteDirectDeliveryRollbackSnapshot rollback = null)
        {
            int slotCount = component.slotCount;

            string effectiveRootControlName = ResolveEffectiveRootControlName(component);
            string effectiveSaveLabel = ResolveEffectiveSaveLabel(component);
            string effectiveLoadLabel = ResolveEffectiveLoadLabel(component);
            string effectiveClearPresetLabel = ResolveEffectiveClearPresetLabel(component);
            string effectiveConfirmLabel = ResolveEffectiveConfirmLabel(component);

            // ── Load icons BEFORE StartAssetEditing (LoadAssetAtPath must run outside
            //    the edit batch or the asset database may not resolve paths correctly) ──
            var iconPresets = AssetDatabase.LoadAssetAtPath<Texture2D>(ASMLiteAssetPaths.IconPresets);

            // Resolve action icons: use component's custom icons when actionIconMode is Custom,
            // falling back to the bundled defaults for any that are null.
            Texture2D bundledSave  = AssetDatabase.LoadAssetAtPath<Texture2D>(ASMLiteAssetPaths.IconSave);
            Texture2D bundledLoad  = AssetDatabase.LoadAssetAtPath<Texture2D>(ASMLiteAssetPaths.IconLoad);
            Texture2D bundledReset = AssetDatabase.LoadAssetAtPath<Texture2D>(ASMLiteAssetPaths.IconReset);

            Texture2D iconSave, iconLoad, iconReset;
            if (component.useCustomSlotIcons && component.actionIconMode == ActionIconMode.Custom)
            {
                iconSave  = component.customSaveIcon  != null ? component.customSaveIcon  : bundledSave;
                iconLoad  = component.customLoadIcon  != null ? component.customLoadIcon  : bundledLoad;
                iconReset = component.customClearIcon != null ? component.customClearIcon : bundledReset;
            }
            else
            {
                iconSave  = bundledSave;
                iconLoad  = bundledLoad;
                iconReset = bundledReset;
            }

            if (iconSave == null)
                Debug.LogWarning("[ASM-Lite] Save icon not found at " + ASMLiteAssetPaths.IconSave + ": controls will have no icon.");

            // ── Build per-slot icon array BEFORE StartAssetEditing ───────────
            // Pass an icon load cache so SameColor/MultiColor modes don't call
            // LoadAssetAtPath once per slot for the same path.
            var slotIcons    = new Texture2D[slotCount];
            var iconLoadCache = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
            for (int slot = 1; slot <= slotCount; slot++)
                slotIcons[slot - 1] = ResolveSlotIcon(component, slot, iconPresets, iconLoadCache);

            // ── Load root menu in-place BEFORE the batch (preserves stable GUID) ──
            var rootMenu = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(ASMLiteAssetPaths.InGeneratedDirectory(generatedDir, ASMLiteAssetPaths.Menu));
            if (rootMenu == null)
            {
                throw new InvalidOperationException("[ASM-Lite] Avatar-owned root menu is missing.");
            }

            string presetsMenuPath = generatedDir + "/" + ASMLiteGeneratedOwnershipPolicy.PresetsMenuFileName;

            // In-memory arrays for references used outside the batch block.
            var confirmMenus      = new VRCExpressionsMenu[slotCount];
            var resetConfirmMenus = new VRCExpressionsMenu[slotCount];
            var slotMenus         = new VRCExpressionsMenu[slotCount];
            // Detach can populate the live graph. Preserve the identities retained by rollback and inbound references.
            var presetsMenu = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(presetsMenuPath)
                ?? ScriptableObject.CreateInstance<VRCExpressionsMenu>();
            for (int slot = 1; slot <= slotCount; slot++)
            {
                confirmMenus[slot - 1] = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>($"{generatedDir}/ASMLite_Slot{slot}_ConfirmMenu.asset");
                resetConfirmMenus[slot - 1] = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>($"{generatedDir}/ASMLite_Slot{slot}_ResetConfirmMenu.asset");
                slotMenus[slot - 1] = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>($"{generatedDir}/ASMLite_Slot{slot}_Menu.asset");
                rollback?.CaptureMenu(confirmMenus[slot - 1]);
                rollback?.CaptureMenu(resetConfirmMenus[slot - 1]);
                rollback?.CaptureMenu(slotMenus[slot - 1]);
            }
            rollback?.CaptureMenu(rootMenu);
            rollback?.CaptureMenu(presetsMenu);

            // ── Batch creation of any missing menus to avoid per-asset import cycles ──
            try
            {
                AssetDatabase.StartAssetEditing();


                for (int slot = 1; slot <= slotCount; slot++)
                {
                    string slotPath         = $"{generatedDir}/ASMLite_Slot{slot}_Menu.asset";
                    string confirmPath      = $"{generatedDir}/ASMLite_Slot{slot}_ConfirmMenu.asset";
                    string resetConfirmPath = $"{generatedDir}/ASMLite_Slot{slot}_ResetConfirmMenu.asset";


                    // Resolve control parameter values for this slot using shared Int encoding.
                    float saveParamValue  = (float)((slot - 1) * 3 + 1);
                    float loadParamValue  = (float)((slot - 1) * 3 + 2);
                    float clearParamValue = (float)((slot - 1) * 3 + 3);

                    // ── Save confirm sub-menu ─────────────────────────────────────
                    var confirmMenu = confirmMenus[slot - 1] ?? ScriptableObject.CreateInstance<VRCExpressionsMenu>();
                    confirmMenu.controls = new List<VRCExpressionsMenu.Control>
                    {
                        new VRCExpressionsMenu.Control
                        {
                            name      = effectiveConfirmLabel,
                            type      = VRCExpressionsMenu.Control.ControlType.Button,
                            parameter = new VRCExpressionsMenu.Control.Parameter { name = CtrlParam },
                            value     = saveParamValue,
                            icon      = iconSave,
                        }
                    };
                    PersistGeneratedMenu(confirmMenu, confirmPath, rollback);
                    confirmMenus[slot - 1] = confirmMenu;

                    // ── Reset confirm sub-menu ────────────────────────────────────
                    var resetConfirmMenu = resetConfirmMenus[slot - 1] ?? ScriptableObject.CreateInstance<VRCExpressionsMenu>();
                    resetConfirmMenu.controls = new List<VRCExpressionsMenu.Control>
                    {
                        new VRCExpressionsMenu.Control
                        {
                            name      = effectiveConfirmLabel,
                            type      = VRCExpressionsMenu.Control.ControlType.Button,
                            parameter = new VRCExpressionsMenu.Control.Parameter { name = CtrlParam },
                            value     = clearParamValue,
                            icon      = iconReset,
                        }
                    };
                    PersistGeneratedMenu(resetConfirmMenu, resetConfirmPath, rollback);
                    resetConfirmMenus[slot - 1] = resetConfirmMenu;

                    // ── Slot sub-menu (Save / Load / Clear Preset) ───────────────────────
                    var slotMenu = slotMenus[slot - 1] ?? ScriptableObject.CreateInstance<VRCExpressionsMenu>();
                    slotMenu.controls = new List<VRCExpressionsMenu.Control>
                    {
                        new VRCExpressionsMenu.Control
                        {
                            name    = effectiveSaveLabel,
                            type    = VRCExpressionsMenu.Control.ControlType.SubMenu,
                            subMenu = confirmMenu,
                            icon    = iconSave,
                        },
                        new VRCExpressionsMenu.Control
                        {
                            name      = effectiveLoadLabel,
                            type      = VRCExpressionsMenu.Control.ControlType.Button,
                            parameter = new VRCExpressionsMenu.Control.Parameter { name = CtrlParam },
                            value     = loadParamValue,
                            icon      = iconLoad,
                        },
                        new VRCExpressionsMenu.Control
                        {
                            name    = effectiveClearPresetLabel,
                            type    = VRCExpressionsMenu.Control.ControlType.SubMenu,
                            subMenu = resetConfirmMenu,
                            icon    = iconReset,
                        },
                    };
                    PersistGeneratedMenu(slotMenu, slotPath, rollback);
                    slotMenus[slot - 1] = slotMenu;
                }
            }
            finally
            {
                // StopAssetEditing is in a finally block so Unity's edit-batch counter is
                // always decremented: even if an exception fires mid-loop. Forgetting this
                // would leave the Editor in a frozen "editing" state requiring a restart.
                AssetDatabase.StopAssetEditing();
            }

            // ── Build the ASM-Lite wrapper menu using in-memory slot references ──
            // StopAssetEditing() has processed the batch; in-memory ScriptableObject
            // references are valid: no LoadAssetAtPath reload needed.
            presetsMenu.controls = new List<VRCExpressionsMenu.Control>();
            for (int slot = 1; slot <= slotCount; slot++)
            {
                presetsMenu.controls.Add(new VRCExpressionsMenu.Control
                {
                    name    = ResolveEffectivePresetControlName(component, slot),
                    type    = VRCExpressionsMenu.Control.ControlType.SubMenu,
                    subMenu = slotMenus[slot - 1], // in-memory reference, not reloaded from disk
                    icon    = slotIcons[slot - 1],
                });
            }
            PersistGeneratedMenu(presetsMenu, presetsMenuPath, rollback);
            // presetsMenu in-memory reference remains valid: no reload needed.

            // ── Point root at the ASM-Lite wrapper (single entry) ────────────
            // Root is mutated in-place so its stable GUID (referenced by VRCFury)
            // is never broken.
            Texture2D effectiveRootControlIcon = ResolveEffectiveRootControlIcon(component, iconPresets);
            rootMenu.controls = new List<VRCExpressionsMenu.Control>
            {
                new VRCExpressionsMenu.Control
                {
                    name    = effectiveRootControlName,
                    type    = VRCExpressionsMenu.Control.ControlType.SubMenu,
                    subMenu = presetsMenu,
                    icon    = effectiveRootControlIcon,
                }
            };

            EditorUtility.SetDirty(rootMenu);
            // SaveAssets is called once in Build() after all three Populate methods complete.

#if ASM_LITE_VERBOSE
            Debug.Log($"[ASM-Lite] PopulateExpressionMenu: generated root + ASM-Lite wrapper + {slotCount} slot menus + {slotCount} confirm menus.");
#endif
        }

        private static void PersistGeneratedMenu(VRCExpressionsMenu menu, string path, ASMLiteDirectDeliveryRollbackSnapshot rollback)
        {
            if (EditorUtility.IsPersistent(menu))
            {
                EditorUtility.SetDirty(menu);
                return;
            }
            if (System.IO.File.Exists(path) || System.IO.File.Exists(path + ".meta"))
                throw new InvalidOperationException("Cannot overwrite an unreadable menu or its metadata at " + path);
            AssetDatabase.CreateAsset(menu, path);
            rollback?.RecordCreatedMenu(path, menu);
        }

        /// <summary>
        /// Resolves the root wrapper menu control name for generated/injected paths.
        /// Uses the trimmed custom value only when explicitly enabled; otherwise falls
        /// back to the baseline Settings Manager contract.
        /// </summary>
        internal static string ResolveEffectiveRootControlName(ASMLiteComponent component)
        {
            if (component == null || !component.useCustomRootName)
                return DefaultRootControlName;

            string trimmed = component.customRootName?.Trim();
            return string.IsNullOrWhiteSpace(trimmed) ? DefaultRootControlName : trimmed;
        }

        internal static string ResolveEffectivePresetNameFormat(ASMLiteComponent component)
        {
            if (component == null || !component.useCustomRootName)
                return DefaultPresetNameFormat;

            string trimmed = component.customPresetNameFormat?.Trim();
            return string.IsNullOrWhiteSpace(trimmed) ? DefaultPresetNameFormat : trimmed;
        }

        internal static string ResolveEffectivePresetControlName(ASMLiteComponent component, int slot)
        {
            if (component == null || !component.useCustomRootName)
                return DefaultPresetNameFormat.Replace("{slot}", slot.ToString(), StringComparison.OrdinalIgnoreCase);

            if (component.customPresetNames != null)
            {
                int index = slot - 1;
                if (index >= 0 && index < component.customPresetNames.Length)
                {
                    string customName = component.customPresetNames[index]?.Trim();
                    if (!string.IsNullOrWhiteSpace(customName))
                        return customName;
                }
            }

            // Legacy fallback for existing serialized format-based customization.
            string legacyFormat = component.customPresetNameFormat?.Trim();
            if (!string.IsNullOrWhiteSpace(legacyFormat))
            {
                if (legacyFormat.IndexOf("{slot}", StringComparison.OrdinalIgnoreCase) >= 0)
                    return legacyFormat.Replace("{slot}", slot.ToString(), StringComparison.OrdinalIgnoreCase).Trim();

                return $"{legacyFormat} {slot}";
            }

            return DefaultPresetNameFormat.Replace("{slot}", slot.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        internal static string ResolveEffectiveSaveLabel(ASMLiteComponent component)
        {
            if (component == null || !component.useCustomRootName)
                return DefaultSaveLabel;

            string trimmed = component.customSaveLabel?.Trim();
            return string.IsNullOrWhiteSpace(trimmed) ? DefaultSaveLabel : trimmed;
        }

        internal static string ResolveEffectiveLoadLabel(ASMLiteComponent component)
        {
            if (component == null || !component.useCustomRootName)
                return DefaultLoadLabel;

            string trimmed = component.customLoadLabel?.Trim();
            return string.IsNullOrWhiteSpace(trimmed) ? DefaultLoadLabel : trimmed;
        }

        internal static string ResolveEffectiveClearPresetLabel(ASMLiteComponent component)
        {
            if (component == null || !component.useCustomRootName)
                return DefaultClearPresetLabel;

            string trimmed = component.customClearPresetLabel?.Trim();
            return string.IsNullOrWhiteSpace(trimmed) ? DefaultClearPresetLabel : trimmed;
        }

        internal static string ResolveEffectiveConfirmLabel(ASMLiteComponent component)
        {
            if (component == null || !component.useCustomRootName)
                return DefaultConfirmLabel;

            string trimmed = component.customConfirmLabel?.Trim();
            return string.IsNullOrWhiteSpace(trimmed) ? DefaultConfirmLabel : trimmed;
        }

        /// <summary>
        /// Resolves root wrapper menu control icon for generated/injected paths.
        /// Root icon customization is available whenever custom icons are enabled.
        /// If the custom root icon is absent, falls back to the bundled presets icon.
        /// </summary>
        internal static Texture2D ResolveEffectiveRootControlIcon(ASMLiteComponent component, Texture2D fallbackIcon)
        {
            if (component == null || !component.useCustomSlotIcons)
                return fallbackIcon;

            return component.customRootIcon != null ? component.customRootIcon : fallbackIcon;
        }

        /// <summary>
        /// Resolves icon for given slot using per-slot override-first behavior.
        /// If customIcons[slot-1] assigned, use it.
        /// Else fall back to selected iconMode (SameColor/MultiColor).
        /// Else fall back to <paramref name="fallback"/>.
        /// All LoadAssetAtPath calls expected before StartAssetEditing.
        /// <paramref name="cache"/> deduplicates repeated gear loads.
        /// </summary>
        private static Texture2D ResolveSlotIcon(
            ASMLiteComponent component, int slot, Texture2D fallback,
            Dictionary<string, Texture2D> cache)
        {
            int index = slot - 1;
            if (component.useCustomSlotIcons
                && component.customIcons != null
                && index >= 0
                && index < component.customIcons.Length
                && component.customIcons[index] != null)
            {
                return component.customIcons[index];
            }

            switch (component.iconMode)
            {
                case IconMode.SameColor:
                {
                    string path = ASMLiteAssetPaths.GearIconPaths[component.selectedGearIndex];
                    if (!cache.TryGetValue(path, out var tex))
                        cache[path] = tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                    return tex != null ? tex : fallback;
                }
                case IconMode.Custom:
                {
                    // Custom mode only uses explicit per-slot overrides; when none exist
                    // we fail closed to the bundled presets icon instead of gear palettes.
                    return fallback;
                }
                case IconMode.MultiColor:
                default:
                {
                    string path = ASMLiteAssetPaths.GearIconPaths[(slot - 1) % ASMLiteAssetPaths.GearIconPaths.Length];
                    if (!cache.TryGetValue(path, out var tex))
                        cache[path] = tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                    return tex != null ? tex : fallback;
                }
            }
        }
    }
}
