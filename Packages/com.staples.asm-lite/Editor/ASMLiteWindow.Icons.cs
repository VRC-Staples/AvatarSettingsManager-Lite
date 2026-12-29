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
        private void DrawRootIconSettings(ASMLiteComponent component)
        {
            Texture2D currentRootIcon = component ? component.customRootIcon : _pendingCustomRootIcon;
            Texture2D newRootIcon = (Texture2D)EditorGUILayout.ObjectField("Root Icon", currentRootIcon, typeof(Texture2D), false);

            if (component)
            {
                SetComponentTexture(component, "Change ASM-Lite Root Icon", ref component.customRootIcon, newRootIcon);
            }
            else
            {
                _pendingCustomRootIcon = newRootIcon;
            }

            EditorGUILayout.HelpBox(
                "If this is empty, ASM-Lite uses its built-in root icon.",
                MessageType.None);
        }

        private void DrawIconMode(ASMLiteComponent component)
        {
            IconMode currentMode = component ? component.iconMode : _pendingIconMode;
            int currentGearIndex = component ? component.selectedGearIndex : _pendingSelectedGearIndex;

            // Slot icon mode selector intentionally excludes Custom.
            // Existing Custom values are migrated to MultiColor the first time this UI is drawn.
            if (currentMode == IconMode.Custom)
            {
                currentMode = IconMode.MultiColor;
                if (component)
                {
                    Undo.RecordObject(component, "Migrate ASM-Lite Slot Icon Mode");
                    component.iconMode = currentMode;
                    EditorUtility.SetDirty(component);
                }
                else
                {
                    _pendingIconMode = currentMode;
                }
            }

            var modeOptions = new[] { "MultiColor", "SameColor" };
            int currentModeIndex = currentMode == IconMode.SameColor ? 1 : 0;
            int newModeIndex = EditorGUILayout.Popup("Icon Mode", currentModeIndex, modeOptions);
            IconMode newMode = newModeIndex == 1 ? IconMode.SameColor : IconMode.MultiColor;

            if (newMode != currentMode)
            {
                if (component)
                {
                    Undo.RecordObject(component, "Change ASM-Lite Icon Mode");
                    component.iconMode = newMode;
                    EditorUtility.SetDirty(component);
                }
                else
                {
                    _pendingIconMode = newMode;
                }
            }

            if (newMode == IconMode.SameColor)
            {
                int newIndex = EditorGUILayout.Popup("Gear Color", currentGearIndex, GearColorNames);
                if (newIndex != currentGearIndex)
                {
                    if (component)
                    {
                        Undo.RecordObject(component, "Change ASM-Lite Gear Color");
                        component.selectedGearIndex = newIndex;
                        EditorUtility.SetDirty(component);
                    }
                    else
                    {
                        _pendingSelectedGearIndex = newIndex;
                    }
                }
                return;
            }

            EditorGUILayout.HelpBox(
                SlotColorLegendHelpText,
                MessageType.None);
        }

        private void DrawSlotIconSelectors(ASMLiteComponent component)
        {
            int slotCount = component ? component.slotCount : _pendingSlotCount;
            Texture2D[] currentCustomIcons = component ? component.customIcons : _pendingCustomIcons;

            if (currentCustomIcons == null || currentCustomIcons.Length != slotCount)
            {
                var resized = new Texture2D[slotCount];
                if (currentCustomIcons != null)
                {
                    int copy = Mathf.Min(currentCustomIcons.Length, slotCount);
                    Array.Copy(currentCustomIcons, resized, copy);
                }

                currentCustomIcons = resized;
                if (component)
                {
                    Undo.RecordObject(component, "Resize ASM-Lite Slot Icons");
                    component.customIcons = resized;
                    EditorUtility.SetDirty(component);
                }
                else
                {
                    _pendingCustomIcons = resized;
                }
            }

            for (int i = 0; i < slotCount; i++)
            {
                Texture2D newTex = (Texture2D)EditorGUILayout.ObjectField(
                    string.Format(PresetIconFieldLabelFormat, i + 1),
                    currentCustomIcons[i],
                    typeof(Texture2D),
                    allowSceneObjects: false);

                if (newTex == currentCustomIcons[i])
                    continue;

                currentCustomIcons[i] = newTex;
                if (component)
                {
                    Undo.RecordObject(component, "Change ASM-Lite Slot Icon");
                    component.customIcons[i] = newTex;
                    EditorUtility.SetDirty(component);
                }
                else
                {
                    _pendingCustomIcons[i] = newTex;
                }
            }

            EditorGUILayout.HelpBox(
                PresetIconOverridesHelpText,
                MessageType.None);
        }

        /// <summary>
        /// Draws Action Icon controls (Save/Load/Clear). Mode auto-derived:
        /// any assigned icon => Custom, all empty => Default.
        /// </summary>
        private void DrawActionIcons(ASMLiteComponent component)
        {
            Texture2D currentSave = component ? component.customSaveIcon : _pendingCustomSaveIcon;
            Texture2D currentLoad = component ? component.customLoadIcon : _pendingCustomLoadIcon;
            Texture2D currentClear = component ? component.customClearIcon : _pendingCustomClearIcon;

            var newSave = (Texture2D)EditorGUILayout.ObjectField(
                "Save Icon", currentSave, typeof(Texture2D), allowSceneObjects: false);
            var newLoad = (Texture2D)EditorGUILayout.ObjectField(
                "Load Icon", currentLoad, typeof(Texture2D), allowSceneObjects: false);
            var newClear = (Texture2D)EditorGUILayout.ObjectField(
                ClearPresetIconFieldLabel, currentClear, typeof(Texture2D), allowSceneObjects: false);

            ActionIconMode desiredMode = (newSave != null || newLoad != null || newClear != null)
                ? ActionIconMode.Custom
                : ActionIconMode.Default;

            if (component)
            {
                bool changed = newSave != currentSave || newLoad != currentLoad || newClear != currentClear;
                bool modeChanged = component.actionIconMode != desiredMode;

                if (changed || modeChanged)
                {
                    Undo.RecordObject(component, "Change ASM-Lite Action Icons");
                    component.customSaveIcon = newSave;
                    component.customLoadIcon = newLoad;
                    component.customClearIcon = newClear;
                    component.actionIconMode = desiredMode;
                    EditorUtility.SetDirty(component);
                }
            }
            else
            {
                _pendingCustomSaveIcon = newSave;
                _pendingCustomLoadIcon = newLoad;
                _pendingCustomClearIcon = newClear;
                _pendingActionIconMode = desiredMode;
            }

            EditorGUILayout.HelpBox(
                "Leave any icon field empty to use ASM-Lite's built-in icon for that action.",
                MessageType.None);
        }

        // ── Wheel Preview ─────────────────────────────────────────────────────

        /// <summary>
        /// Resolves and caches the icon textures used by the preview wheel.
        /// Exits immediately if the settings signature is unchanged.
        /// </summary>
        private void RefreshPreviewCache(
            int slotCount, IconMode iconMode, int gearIndex,
            bool useCustomSlotIcons,
            ActionIconMode actionIconMode,
            Texture2D[] customIcons, Texture2D customSave, Texture2D customLoad, Texture2D customClear)
        {
            int modeInt       = (int)iconMode;
            int actionModeInt = (int)actionIconMode;

            if (_previewFallback == null)
            {
                _previewFallback = new Texture2D(1, 1);
                _previewFallback.SetPixel(0, 0, new Color(0.35f, 0.35f, 0.35f));
                _previewFallback.Apply();
            }

            // Load bundled defaults once; used for preview fallback even in custom mode.
            _cachedIconSave   ??= AssetDatabase.LoadAssetAtPath<Texture2D>(ASMLiteAssetPaths.IconSave);
            _cachedIconLoad   ??= AssetDatabase.LoadAssetAtPath<Texture2D>(ASMLiteAssetPaths.IconLoad);
            _cachedIconClear  ??= AssetDatabase.LoadAssetAtPath<Texture2D>(ASMLiteAssetPaths.IconReset);
            _cachedFlowArrow  ??= AssetDatabase.LoadAssetAtPath<Texture2D>("Packages/com.staples.asm-lite/Icons/FlowArrow.png");

            Texture2D bundledSave   = _cachedIconSave ?? _previewFallback;
            Texture2D bundledLoad   = _cachedIconLoad ?? _previewFallback;
            Texture2D bundledClear  = _cachedIconClear ?? _previewFallback;

            bool dirty = _previewSlotCount      != slotCount
                      || _previewIconMode       != modeInt
                      || _previewGearIndex      != gearIndex
                      || _previewActionIconMode != actionModeInt;

            if (!dirty && _previewGearTextures != null
                && _previewGearTextures.Length == slotCount)
            {
                for (int i = 0; i < slotCount; i++)
                {
                    Texture2D expected;
                    if (useCustomSlotIcons
                        && customIcons != null
                        && i < customIcons.Length
                        && customIcons[i] != null)
                    {
                        expected = customIcons[i];
                    }
                    else
                    {
                        if (iconMode == IconMode.SameColor)
                        {
                            expected = AssetDatabase.LoadAssetAtPath<Texture2D>(
                                ASMLiteAssetPaths.GearIconPaths[gearIndex]) ?? _previewFallback;
                        }
                        else
                        {
                            expected = AssetDatabase.LoadAssetAtPath<Texture2D>(
                                ASMLiteAssetPaths.GearIconPaths[i % ASMLiteAssetPaths.GearIconPaths.Length]) ?? _previewFallback;
                        }
                    }

                    if (_previewGearTextures[i] != expected) { dirty = true; break; }
                }

                Texture2D expectedSave = actionIconMode == ActionIconMode.Custom
                    ? (customSave ?? bundledSave)
                    : bundledSave;
                Texture2D expectedLoad = actionIconMode == ActionIconMode.Custom
                    ? (customLoad ?? bundledLoad)
                    : bundledLoad;
                Texture2D expectedClear = actionIconMode == ActionIconMode.Custom
                    ? (customClear ?? bundledClear)
                    : bundledClear;

                if (_previewSaveIcon != expectedSave
                    || _previewLoadIcon != expectedLoad
                    || _previewClearIcon != expectedClear)
                    dirty = true;
            }
            else dirty = true;

            if (!dirty) return;

            _previewGearTextures = new Texture2D[slotCount];
            for (int slot = 1; slot <= slotCount; slot++)
            {
                Texture2D tex = null;
                int idx = slot - 1;

                if (useCustomSlotIcons
                    && customIcons != null
                    && idx < customIcons.Length
                    && customIcons[idx] != null)
                {
                    tex = customIcons[idx];
                }
                else if (iconMode == IconMode.SameColor)
                {
                    tex = AssetDatabase.LoadAssetAtPath<Texture2D>(
                        ASMLiteAssetPaths.GearIconPaths[gearIndex]);
                }
                else
                {
                    tex = AssetDatabase.LoadAssetAtPath<Texture2D>(
                        ASMLiteAssetPaths.GearIconPaths[idx % ASMLiteAssetPaths.GearIconPaths.Length]);
                }

                _previewGearTextures[idx] = tex != null ? tex : _previewFallback;
            }

            if (actionIconMode == ActionIconMode.Custom)
            {
                _previewSaveIcon  = customSave  != null ? customSave  : bundledSave;
                _previewLoadIcon  = customLoad  != null ? customLoad  : bundledLoad;
                _previewClearIcon = customClear != null ? customClear : bundledClear;
            }
            else
            {
                _previewSaveIcon  = bundledSave;
                _previewLoadIcon  = bundledLoad;
                _previewClearIcon = bundledClear;
            }

            _previewSlotCount      = slotCount;
            _previewIconMode       = modeInt;
            _previewGearIndex      = gearIndex;
            _previewActionIconMode = actionModeInt;
        }

        /// <summary>
        /// Draws expression menu preview flow: Root Menu → Slots Menu → Action Submenu.
        /// All three dials use same size and sit in one horizontal flow with arrows.
        /// </summary>
        private void DrawWheelPreview()
        {
            EditorGUILayout.LabelField("Expression Menu Preview", EditorStyles.miniBoldLabel);
            EditorGUILayout.LabelField(PreviewFlowSubtitle, EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.Space(6f);

            float availWidth = EditorGUIUtility.currentViewWidth - 40f;
            const float connectorWidth = 60f;
            const float gap = 8f;
            const float titleHeight = 16f;

            float dialSize = Mathf.Clamp((availWidth - (connectorWidth * 2f) - (gap * 4f)) / 3f, 120f, 220f);
            float rootIconSize = Mathf.Clamp(dialSize * 0.22f, 28f, 54f);

            float totalWidth = dialSize * 3f + connectorWidth * 2f + gap * 4f;
            float rowHeight = titleHeight + dialSize + 2f;
            Rect rowRect = GUILayoutUtility.GetRect(0f, rowHeight, GUILayout.ExpandWidth(true));

            if (!ShouldRenderWheelPreview(Event.current.type))
                return;

            var component = GetOrRefreshComponent();

            int            slotCount   = component ? component.slotCount        : _pendingSlotCount;
            IconMode       iconMode    = component ? component.iconMode          : _pendingIconMode;
            int            gearIndex   = component ? component.selectedGearIndex : _pendingSelectedGearIndex;
            bool           useCustomSlotIcons = component ? component.useCustomSlotIcons : _pendingUseCustomSlotIcons;
            ActionIconMode actionMode  = ResolvePreviewActionIconMode(
                component,
                _pendingUseCustomSlotIcons,
                _pendingActionIconMode);
            Texture2D[]    customIcons = component ? component.customIcons         : _pendingCustomIcons;
            Texture2D      customSave  = component ? component.customSaveIcon      : _pendingCustomSaveIcon;
            Texture2D      customLoad  = component ? component.customLoadIcon      : _pendingCustomLoadIcon;
            Texture2D      customClear = component ? component.customClearIcon     : _pendingCustomClearIcon;

            RefreshPreviewCache(slotCount, iconMode, gearIndex, useCustomSlotIcons, actionMode,
                customIcons, customSave, customLoad, customClear);

            if (_previewBackIcon == null)
                _previewBackIcon = AssetDatabase.LoadAssetAtPath<Texture2D>(
                    ASMLiteAssetPaths.IconBackArrow) ?? _previewFallback;

            Texture2D rootFallbackIcon = AssetDatabase.LoadAssetAtPath<Texture2D>(ASMLiteAssetPaths.IconPresets) ?? _previewFallback;
            Texture2D rootPreviewIcon = component
                ? ASMLiteBuilder.ResolveEffectiveRootControlIcon(component, rootFallbackIcon)
                : ((useCustomSlotIcons && _pendingCustomRootIcon != null) ? _pendingCustomRootIcon : rootFallbackIcon);
            string rootPreviewName = ResolveEffectiveRootNameForPreview(component);
            string[] actionLabels = ResolveEffectiveActionLabelsForPreview(component);

            float startX = rowRect.x + Mathf.Max(0f, (rowRect.width - totalWidth) * 0.5f);
            float y = rowRect.y;

            Rect rootDialRect = new Rect(startX, y + titleHeight, dialSize, dialSize);
            Rect arrow1Rect = new Rect(rootDialRect.xMax + gap, rootDialRect.y, connectorWidth, dialSize);
            Rect presetsDialRect = new Rect(arrow1Rect.xMax + gap, rootDialRect.y, dialSize, dialSize);
            Rect arrow2Rect = new Rect(presetsDialRect.xMax + gap, rootDialRect.y, connectorWidth, dialSize);
            Rect actionDialRect = new Rect(arrow2Rect.xMax + gap, rootDialRect.y, dialSize, dialSize);

            var titleStyle = new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.UpperCenter };
            GUI.Label(new Rect(rootDialRect.x, y, rootDialRect.width, titleHeight), "Root Menu", titleStyle);
            GUI.Label(new Rect(presetsDialRect.x, y, presetsDialRect.width, titleHeight), PreviewMiddleDialTitle, titleStyle);
            GUI.Label(new Rect(actionDialRect.x, y, actionDialRect.width, titleHeight), "Action Submenu", titleStyle);

            if (_mainWheelIcons == null || _mainWheelIcons.Length != slotCount + 1
                || _mainWheelLabels == null || _mainWheelLabels.Length != slotCount + 1)
            {
                _mainWheelIcons  = new Texture2D[slotCount + 1];
                _mainWheelLabels = new string[slotCount + 1];
            }

            _mainWheelLabels[0] = "Back";
            for (int i = 0; i < slotCount; i++)
            {
                _mainWheelLabels[i + 1] = component
                    ? ASMLiteBuilder.ResolveEffectivePresetControlName(component, i + 1)
                    : ResolveEffectivePendingPresetLabelForPreview(i);
            }

            _mainWheelIcons[0] = _previewBackIcon;
            for (int i = 0; i < slotCount; i++)
                _mainWheelIcons[i + 1] = _previewGearTextures[i];

            DrawRootDialPreview(rootDialRect, rootPreviewIcon, rootPreviewName, rootIconSize);
            DrawFlowArrow(arrow1Rect);
            DrawRadialWheel(presetsDialRect, _mainWheelIcons, _mainWheelLabels);
            DrawFlowArrow(arrow2Rect);
            DrawRadialWheel(actionDialRect, new[] { _previewBackIcon, _previewSaveIcon, _previewLoadIcon, _previewClearIcon }, actionLabels);
        }

        private void DrawRootDialPreview(Rect cropRect, Texture2D icon, string rootName, float iconSize)
        {
            // Clip all drawing to crop rect so overhang is naturally cut off.
            GUI.BeginGroup(cropRect);

            // Zoomed crop of left wheel segment (Slot-3-like wedge).
            float cx = cropRect.width * 0.90f;
            float cy = cropRect.height * 0.50f;

            // Keep original circle scale; clipping removes overhang.
            float outerR = Mathf.Min(cropRect.width, cropRect.height) * 0.90f;
            float innerR = outerR / 3f;

            var oldHandles = Handles.color;

            // Fill dial body only (outside curve remains transparent).
            Handles.color = s_wheelColorMain;
            Handles.DrawSolidDisc(new Vector3(cx, cy, 0f), Vector3.forward, outerR - 1f);

            Handles.color = new Color(s_wheelColorBorder.r, s_wheelColorBorder.g, s_wheelColorBorder.b, 0.55f);

            float a1 = Mathf.Deg2Rad * 135f;
            float a2 = Mathf.Deg2Rad * 225f;
            var p1Inner = new Vector3(cx + Mathf.Cos(a1) * innerR, cy + Mathf.Sin(a1) * innerR, 0f);
            var p1Outer = new Vector3(cx + Mathf.Cos(a1) * (outerR - 1f), cy + Mathf.Sin(a1) * (outerR - 1f), 0f);
            var p2Inner = new Vector3(cx + Mathf.Cos(a2) * innerR, cy + Mathf.Sin(a2) * innerR, 0f);
            var p2Outer = new Vector3(cx + Mathf.Cos(a2) * (outerR - 1f), cy + Mathf.Sin(a2) * (outerR - 1f), 0f);
            Handles.DrawLine(p1Inner, p1Outer);
            Handles.DrawLine(p2Inner, p2Outer);

            Handles.color = s_wheelColorBorder;
            Handles.DrawWireArc(new Vector3(cx, cy, 0f), Vector3.forward, new Vector3(Mathf.Cos(a1), Mathf.Sin(a1), 0f), 90f, outerR - 1f);

            Handles.color = s_wheelColorInner;
            Handles.DrawSolidDisc(new Vector3(cx, cy, 0f), Vector3.forward, innerR);
            Handles.color = s_wheelColorBorder;
            Handles.DrawWireDisc(new Vector3(cx, cy, 0f), Vector3.forward, innerR);
            Handles.color = oldHandles;

            // Icon centered in zoomed wedge around 180°.
            float iconRadius = outerR * 0.66f;
            float ix = cx - iconRadius - iconSize * 0.5f;
            float iy = cy - iconSize * 0.5f;
            Rect iconRect = new Rect(ix, iy, iconSize, iconSize);
            GUI.DrawTexture(iconRect, icon ?? _previewFallback, ScaleMode.ScaleToFit, true);

            string displayName = string.IsNullOrWhiteSpace(rootName)
                ? ASMLiteBuilder.DefaultRootControlName
                : rootName;
            var centeredMini = new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.UpperCenter
            };
            Rect labelRect = new Rect(iconRect.x - 24f, iconRect.yMax + 2f, iconRect.width + 48f, 16f);
            GUI.Label(labelRect, displayName, centeredMini);

            GUI.EndGroup();
        }

             private void DrawFlowArrow(Rect rect)
        {
            // Draw cached arrow icon centered in rect with small margin.
            if (_cachedFlowArrow != null)
            {
                float margin = 8f;
                float iconWidth = rect.width - margin * 2f;
                float iconHeight = rect.height - margin * 2f;
                Rect iconRect = new Rect(
                    rect.center.x - iconWidth * 0.5f,
                    rect.center.y - iconHeight * 0.5f,
                    iconWidth,
                    iconHeight);
                GUI.DrawTexture(iconRect, _cachedFlowArrow, ScaleMode.ScaleToFit);
            }
        }

        /// <summary>
        /// Draws a VRC-style radial menu wheel using GestureManager exact dimensions and colors.
        /// Slot 0 is always at the top (12 o'clock) and goes clockwise.
        /// </summary>
        private void DrawRadialWheel(Rect rect, Texture2D[] icons, string[] labels)
        {
            int count = icons.Length;
            if (count == 0) return;

            float cx = rect.center.x;
            float cy = rect.center.y;

            // GestureManager: Size=300, radius=150. Scale proportionally.
            float scale      = rect.width / 300f;
            float outerR     = rect.width * 0.5f;         // 150px at 300
            float innerR     = rect.width / 6f;            // 50px at 300 (InnerSize/2 = 100/2)
            float iconRadius = rect.width / 3f;            // 100px at 300 (Size/3)
            float iconSize   = rect.width * 0.22f;         // ~66px at 300
            float halfIcon   = iconSize * 0.5f;

            var origColor   = GUI.color;
            var origHandles = Handles.color;

            // Fill dial body only (outside circle stays transparent).
            Handles.color = s_wheelColorMain;
            Handles.DrawSolidDisc(new Vector3(cx, cy), Vector3.forward, outerR - 1f);

            // Outer ring.
            Handles.color = s_wheelColorBorder;
            Handles.DrawWireDisc(new Vector3(cx, cy), Vector3.forward, outerR - 1f);

            // Segment dividers: 2px lines between icons, offset by half a step.
            float angleStep = 360f / count;
            Handles.color = new Color(s_wheelColorBorder.r, s_wheelColorBorder.g, s_wheelColorBorder.b, 0.55f);
            for (int i = 0; i < count; i++)
            {
                float a = Mathf.Deg2Rad * (i * angleStep - 90f + angleStep * 0.5f);
                var p0 = new Vector3(cx + Mathf.Cos(a) * innerR,       cy + Mathf.Sin(a) * innerR,       0f);
                var p1 = new Vector3(cx + Mathf.Cos(a) * (outerR - 1f), cy + Mathf.Sin(a) * (outerR - 1f), 0f);
                Handles.DrawLine(p0, p1);
            }

            // Inner hub circle (RadialInner color, with teal border).
            Handles.color = s_wheelColorInner;
            Handles.DrawSolidDisc(new Vector3(cx, cy), Vector3.forward, innerR);
            Handles.color = s_wheelColorBorder;
            Handles.DrawWireDisc(new Vector3(cx, cy), Vector3.forward, innerR);

            // Icons and labels.
            // Reuse cached GUIStyle. Only update fontSize (depends on scale).
            if (_radialLabelStyle == null)
            {
                _radialLabelStyle = new GUIStyle(EditorStyles.miniLabel)
                {
                    alignment = TextAnchor.UpperCenter,
                    normal    = { textColor = new Color(1f, 1f, 1f, 0.82f) }
                };
            }
            _radialLabelStyle.fontSize = Mathf.Max(7, Mathf.RoundToInt(8f * scale));
            var labelStyle = _radialLabelStyle;

            for (int i = 0; i < count; i++)
            {
                float angleRad = Mathf.Deg2Rad * (i * angleStep - 90f);
                float ix = cx + Mathf.Cos(angleRad) * iconRadius;
                float iy = cy + Mathf.Sin(angleRad) * iconRadius;

                Rect iconRect = new Rect(ix - halfIcon, iy - halfIcon, iconSize, iconSize);
                GUI.color = Color.white;
                GUI.DrawTexture(iconRect, icons[i] ?? _previewFallback, ScaleMode.ScaleToFit, alphaBlend: true);

                if (labels != null && i < labels.Length)
                {
                    float lblWidth = iconSize * 2.2f;
                    Rect lblRect = new Rect(ix - lblWidth * 0.5f, iy + halfIcon + 1f, lblWidth, 14f);
                    GUI.Label(lblRect, labels[i], labelStyle);
                }
            }

            Handles.color = origHandles;
            GUI.color     = origColor;
        }
    }
}
