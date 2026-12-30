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
    /// <summary>
    /// ASM-Lite main editor window. Opens via Tools → .Staples. → ASM-Lite.
    ///
    /// Provides:
    ///   • Avatar hierarchy picker
    ///   • Slot count configuration (editable before add; locked after)
    ///   • Status / diagnostics panel
    ///   • "Add ASM-Lite Prefab" button: adds prefab and immediately bakes assets
    ///   • "Rebuild ASM-Lite" button: re-bakes when prefab already present
    /// </summary>
    public partial class ASMLiteWindow : EditorWindow
    {
        // ── State ─────────────────────────────────────────────────────────────

        private VRCAvatarDescriptor _selectedAvatar;
        private Vector2             _scrollPos;

        // Pending customization draft: shown before the prefab is added, applied on add,
        // and refreshed from the selected avatar component when present.
        private readonly ASMLiteCustomizationDraft _customizationDraft = ASMLiteCustomizationDraft.CreateDefault();

        private int _pendingSlotCount { get => _customizationDraft.SlotCount; set => _customizationDraft.SlotCount = value; }
        private IconMode _pendingIconMode { get => _customizationDraft.IconMode; set => _customizationDraft.IconMode = value; }
        private int _pendingSelectedGearIndex { get => _customizationDraft.SelectedGearIndex; set => _customizationDraft.SelectedGearIndex = value; }
        private bool _pendingUseCustomSlotIcons { get => _customizationDraft.UseCustomSlotIcons; set => _customizationDraft.UseCustomSlotIcons = value; }
        private Texture2D[] _pendingCustomIcons { get => _customizationDraft.CustomIcons; set => _customizationDraft.CustomIcons = value; }
        private ActionIconMode _pendingActionIconMode { get => _customizationDraft.ActionIconMode; set => _customizationDraft.ActionIconMode = value; }
        private Texture2D _pendingCustomSaveIcon { get => _customizationDraft.CustomSaveIcon; set => _customizationDraft.CustomSaveIcon = value; }
        private Texture2D _pendingCustomLoadIcon { get => _customizationDraft.CustomLoadIcon; set => _customizationDraft.CustomLoadIcon = value; }
        private Texture2D _pendingCustomClearIcon { get => _customizationDraft.CustomClearIcon; set => _customizationDraft.CustomClearIcon = value; }
        private bool _pendingUseCustomRootIcon { get => _customizationDraft.UseCustomRootIcon; set => _customizationDraft.UseCustomRootIcon = value; }
        private Texture2D _pendingCustomRootIcon { get => _customizationDraft.CustomRootIcon; set => _customizationDraft.CustomRootIcon = value; }
        private bool _pendingUseCustomRootName { get => _customizationDraft.UseCustomRootName; set => _customizationDraft.UseCustomRootName = value; }
        private string _pendingCustomRootName { get => _customizationDraft.CustomRootName; set => _customizationDraft.CustomRootName = value; }
        private string[] _pendingCustomPresetNames { get => _customizationDraft.CustomPresetNames; set => _customizationDraft.CustomPresetNames = value; }
        private string _pendingCustomPresetNameFormat { get => _customizationDraft.CustomPresetNameFormat; set => _customizationDraft.CustomPresetNameFormat = value; }
        private string _pendingCustomSaveLabel { get => _customizationDraft.CustomSaveLabel; set => _customizationDraft.CustomSaveLabel = value; }
        private string _pendingCustomLoadLabel { get => _customizationDraft.CustomLoadLabel; set => _customizationDraft.CustomLoadLabel = value; }
        private string _pendingCustomClearPresetLabel { get => _customizationDraft.CustomClearPresetLabel; set => _customizationDraft.CustomClearPresetLabel = value; }
        private string _pendingCustomConfirmLabel { get => _customizationDraft.CustomConfirmLabel; set => _customizationDraft.CustomConfirmLabel = value; }
        private bool _pendingUseCustomInstallPath { get => _customizationDraft.UseCustomInstallPath; set => _customizationDraft.UseCustomInstallPath = value; }
        private string _pendingCustomInstallPath { get => _customizationDraft.CustomInstallPath; set => _customizationDraft.CustomInstallPath = value; }
        private bool _pendingUseParameterExclusions { get => _customizationDraft.UseParameterExclusions; set => _customizationDraft.UseParameterExclusions = value; }
        private string[] _pendingExcludedParameterNames { get => _customizationDraft.ExcludedParameterNames; set => _customizationDraft.ExcludedParameterNames = value; }
        private bool _pendingUseVendorizedGeneratedAssets { get => _customizationDraft.UseVendorizedGeneratedAssets; set => _customizationDraft.UseVendorizedGeneratedAssets = value; }
        private string _pendingVendorizedGeneratedAssetsPath { get => _customizationDraft.VendorizedGeneratedAssetsPath; set => _customizationDraft.VendorizedGeneratedAssetsPath = value; }

        // Cached component reference: rebuilt when avatar or scene changes.
        private ASMLiteComponent _cachedComponent;
        private ASMLiteInstallationState? _cachedToolState;
        private ASMLiteParameterBudget? _cachedDisplayBudget;
        private VRCAvatarDescriptor _displayBudgetAvatar;
        private ASMLiteComponent _displayBudgetComponent;
        private VRCExpressionParameters _displayBudgetParameters;
        private VRCExpressionParameters.Parameter[] _displayBudgetSchema;
        private int _displayBudgetSlotCount;
        private bool _displayBudgetUseExclusions;
        private bool _displayBudgetIncludeEmotes;
        private string[] _displayBudgetExclusions = Array.Empty<string>();
        private bool _displayBudgetIsUpdating;

        // Parameter count returned by the last successful build (post-VRCFury clone).
        // -1 means no build has run yet this session.
        private int _discoveredParamCount = -1;

        // Icon settings foldouts (hierarchy-style UI groups).
        private bool _iconsRootFoldout = true;
        private bool _iconsActionFoldout = true;
        private bool _iconsSlotFoldout = true;

        // Action hierarchy disclosure state. Advanced maintenance actions stay hidden
        // until explicitly expanded by the user.
        [SerializeField] private bool _showAdvancedActions;
        [NonSerialized] private AsmLiteWindowAction? _queuedVisibleAutomationAction;
        [NonSerialized] private VRCAvatarDescriptor _queuedVisibleAutomationAvatar;
        [NonSerialized] private bool _queuedVisibleAutomationDispatchPending;
        [NonSerialized] private ASMLiteWindowSmokeCallbacks _smokePresentationCallbacks;
        internal static Func<ASMLiteWindow, ASMLiteWindowSmokeCallbacks> SmokePresentationFactory;

        // ── Install Path Tree ─────────────────────────────────────────────────

        // Which nodes in the install-path tree are expanded (keyed by full path).
        private readonly HashSet<string> _expandedInstallPaths = new HashSet<string>(StringComparer.Ordinal);

        // Scroll position for the install-path tree view.
        private Vector2 _installPathTreeScrollPos;

        // User-draggable height of the install-path tree scroll area.
        private float _installPathTreeHeight = 240f;

        // True while the user is dragging the tree resize handle.
        private bool _isDraggingTreeResize;

        // ── Parameter Checklist ───────────────────────────────────────────────

        private Vector2 _paramChecklistScrollPos;
        private float _paramChecklistHeight = 160f;
        private bool _isDraggingParamResize;
        private string[] _cachedParamList;
        private bool _cachedIncludeEmotes;
        private VRCAvatarDescriptor _lastParamListAvatar;
        private ParamTreeNode _cachedParamTree;
        private readonly HashSet<string> _expandedParamMenuPaths = new HashSet<string>(StringComparer.Ordinal);

        // Cached tree; rebuilt when the selected avatar changes.
        private MenuTreeNode _cachedInstallPathTree;
        private VRCAvatarDescriptor _lastInstallPathTreeAvatar;

        // ── Wheel Preview Cache ───────────────────────────────────────────────

        // Resolved gear textures for the current settings. Rebuilt whenever
        // mode, color index, slot count, or custom icons change.
        private Texture2D[] _previewGearTextures;
        private Texture2D   _previewSaveIcon;
        private Texture2D   _previewLoadIcon;
        private Texture2D   _previewClearIcon;
        private Texture2D   _previewBackIcon;

        // Signature of the last preview build: used to detect staleness.
        private int    _previewSlotCount      = -1;
        private int    _previewIconMode       = -1;
        private int    _previewGearIndex      = -1;
        private int    _previewActionIconMode = -1;

        // Cached arrays for the main wheel. Rebuilt only when slot count or icons change.
        private Texture2D[] _mainWheelIcons;
        private string[]    _mainWheelLabels;

        // Sub-wheel arrays are invariant. Allocate once as static readonly.
        private static readonly string s_subWheelBackLabel = "Back";


        // Fallback grey square drawn when a custom icon slot is unassigned.
        private Texture2D _previewFallback;

        // Bundled action icons: loaded once and held until domain reload.
        // These paths never change at runtime so there is no reason to reload
        // them on every preview cache invalidation.
        private Texture2D _cachedIconSave;
        private Texture2D _cachedIconLoad;
        private Texture2D _cachedIconClear;
        private Texture2D _cachedFlowArrow;

        // ── Banner ────────────────────────────────────────────────────────────

        private const string BannerPath = "Packages/com.staples.asm-lite/Icons/banner.png";
        private const float BannerMaxDrawWidth = 1200f;
        private const float SectionGap = 12f;

        // ── Radial wheel style cache ──────────────────────────────────────────

        // Colors declared once. Color is a struct, and static readonly keeps intent explicit.
        // makes the intent explicit and avoids accidental per-call reconstruction.
        private static readonly Color s_wheelColorMain   = new Color(0.14f, 0.18f, 0.20f);
        private static readonly Color s_wheelColorBorder = new Color(0.10f, 0.35f, 0.38f);
        private static readonly Color s_wheelColorInner  = new Color(0.21f, 0.24f, 0.27f);
        private static readonly Color s_separatorColor   = new Color(0.10f, 0.35f, 0.38f, 0.20f);
        private static readonly Color s_sectionBorderColor = new Color(0.10f, 0.35f, 0.38f, 0.32f);
        private static readonly Color s_sectionTintColor = new Color(0.12f, 0.16f, 0.18f, 0.12f);

        // GUIStyle cached across repaints. Rebuilt lazily when null (domain reload).
        // Only fontSize is updated per call; cloning on every repaint is expensive.
        private GUIStyle _radialLabelStyle;
        private GUIStyle _sectionCardStyle;
        private GUIStyle _sectionContentStyle;
        // Loaded once on first draw, never reloaded mid-session.
        private Texture2D _bannerTexture;

        // ── Static GUIContent ─────────────────────────────────────────────────

        private const string SlotCountTooltipActive =
            "How many presets your avatar has. Each preset can hold a full snapshot of your settings.";

        private const string SlotCountTooltipPending =
            "How many presets to add. Each preset lets you save and load a full set of avatar settings.";

        private const string SlotColorLegendHelpText =
            "Each preset uses a different gear color for quick visual scanning.\nPresets 1 to 4: Blue, Red, Green, Purple\nPresets 5 to 8: Cyan, Orange, Pink, Yellow";
        private static readonly string[] GearColorNames = { "Blue", "Red", "Green", "Purple", "Cyan", "Orange", "Pink", "Yellow" };

        private const string PreviewFlowSubtitle = "Flow: Root Menu → Presets Menu → Action Submenu";
        private const string PreviewMiddleDialTitle = "Presets Menu";

        private const string StatusPackageManagedText =
            "Status: Ready to edit. ASM-Lite is attached to this avatar and can be updated here.";

        private const string StatusVendorizedAttachedText =
            "Status: Vendorized. ASM-Lite is still editable, and generated files are also copied to Assets/ASM-Lite.";

        private const string StatusVendorizedDetachedText =
            "Status: Vendorized. This avatar is using ASM-Lite files copied under Assets/ASM-Lite, but the editable ASM-Lite object is not attached.";

        private const string StatusDetachedText =
            "Status: Baked only. This avatar has ASM-Lite data, but the editable ASM-Lite object is not attached.";

        private const string StatusNotInstalledText =
            "Status: Not installed. ASM-Lite has not been added to this avatar yet.";

        private const string AttachedComponentInfoText = "✓ ASM-Lite is attached to this avatar.";

        private const string AttachedCountSummaryFormat =
            "✓ {0} custom parameter(s) are being saved across {1} preset(s).";

        private const string DescriptorCountSourceText =
            "This estimate includes supported VRCFury settings. Rebuild to apply your selection.";

        private const string MissingExpressionParametersWarningText =
            "⚠ This avatar has no Expression Parameters asset assigned yet.";

        private const string ParameterImportPendingWarningText =
            "⚠ Avatar parameter data is still importing in Unity. Please wait a moment.";

        private const string ToggleBrokerCollisionWarningFormat =
            "[Toggle Broker] Last setup reserved {0} name(s) and auto-adjusted conflicting names: preflight={1}, intra-candidate={2}.";

        private const string ToggleBrokerNoCollisionInfoFormat =
            "[Toggle Broker] Last setup reserved {0} name(s). No naming conflicts needed adjustment.";

        private const string DetachedOrVendorizedNoComponentText =
            "ASM-Lite is in baked-only mode on this avatar. Use the option below to return to editable package mode.";

        private const string NotInstalledNoComponentText =
            "ASM-Lite is not on this avatar yet.\nSet your options above, then click \"Add ASM-Lite Prefab\".";

        private const string DetachDescriptionText = AsmLiteWindowActionModel.DetachDescriptionText;

        private const string ChangedPresetCountHelpText =
            "Changed preset count? Click \"Rebuild ASM-Lite\" to apply it.";

        private const string PresetIconsFoldoutTitle = "Preset Icons";
        private const string PresetNameLabelFormat = "Preset {0}";
        private const string ClearPresetLabel = "Clear Preset";
        private const string PresetIconFieldLabelFormat = "Preset {0} Icon";
        private const string ClearPresetIconFieldLabel = "Clear Preset Icon";
        private const string RootMenuFieldLabel = "Root Menu";
        private const string SaveFieldLabel = "Save";
        private const string LoadFieldLabel = "Load";
        private const string ConfirmFieldLabel = "Confirm";
        private const string NameFallbackGuidanceText = "Leave any name field blank to use ASM-Lite's default menu name for that item.";
        private const string NamingSectionRootHeader = "Root Menu Name";
        private const string NamingSectionPresetHeader = "Preset Names";
        private const string NamingSectionActionHeader = "Action Labels";

        private const string PresetIconOverridesHelpText =
            "A preset icon set here overrides the selected Icon Mode for that preset only.\nEmpty presets keep the normal Icon Mode icon.";

        private static readonly GUIContent s_slotCountLabelActive =
            new GUIContent("Preset Count", SlotCountTooltipActive);

        private static readonly GUIContent s_slotCountLabelPending =
            new GUIContent("Preset Count", SlotCountTooltipPending);

        // ── Open ──────────────────────────────────────────────────────────────

        [MenuItem("Tools/.Staples./ASM-Lite")]
        public static void Open()
        {
            OpenForAutomation();
        }

        internal static ASMLiteWindow OpenForAutomation()
        {
            var win = GetWindow<ASMLiteWindow>(title: ".Staples. ASM-Lite");
            win.minSize = new Vector2(600, 680);
            win.Show();
            win.Focus();
            return win;
        }

        private void OnEnable()
        {
            Undo.undoRedoPerformed += HandleEditorStateChanged;
            EditorApplication.hierarchyChanged += HandleEditorStateChanged;
            EditorApplication.projectChanged += HandleEditorStateChanged;
            ObjectChangeEvents.changesPublished += HandleParameterBudgetObjectChanges;
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= HandleEditorStateChanged;
            EditorApplication.hierarchyChanged -= HandleEditorStateChanged;
            EditorApplication.projectChanged -= HandleEditorStateChanged;
            ObjectChangeEvents.changesPublished -= HandleParameterBudgetObjectChanges;
            EditorApplication.delayCall -= ExecuteQueuedVisibleAutomationAction;
            _queuedVisibleAutomationAction = null;
            _queuedVisibleAutomationAvatar = null;
            _queuedVisibleAutomationDispatchPending = false;
            _smokePresentationCallbacks?.Dispose();
            _smokePresentationCallbacks = null;
        }

        private void HandleEditorStateChanged()
        {
            InvalidateCachedEditorState();
            Repaint();
        }

        private void HandleParameterBudgetObjectChanges(ref ObjectChangeEventStream changes)
        {
            for (int i = 0; i < changes.length; i++)
            {
                if (changes.GetEventType(i) == ObjectChangeKind.ChangeGameObjectOrComponentProperties)
                {
                    changes.GetChangeGameObjectOrComponentPropertiesEvent(i, out var change);
                    HandleParameterBudgetInputChanged(EditorUtility.InstanceIDToObject(change.instanceId));
                }
                else if (changes.GetEventType(i) == ObjectChangeKind.ChangeAssetObjectProperties)
                {
                    changes.GetChangeAssetObjectPropertiesEvent(i, out var change);
                    HandleParameterBudgetInputChanged(EditorUtility.InstanceIDToObject(change.instanceId));
                }
            }
        }

        internal void HandleParameterBudgetInputChanged(UnityEngine.Object changed)
        {
            if (!_selectedAvatar || changed == null)
                return;

            var transform = changed is Component component ? component.transform
                : changed is GameObject gameObject ? gameObject.transform : null;
            if ((transform != null && transform.IsChildOf(_selectedAvatar.transform))
                || changed is VRCExpressionParameters || changed is VRCExpressionsMenu
                || changed is AnimatorController
                || (changed is GameObject && EditorUtility.IsPersistent(changed)))
            {
                _cachedDisplayBudget = null;
                Repaint();
            }
        }

        // ── GUI ───────────────────────────────────────────────────────────────

        private void OnGUI()
        {
            // Draw the banner outside the scroll view so it sits flush with the window top.
            DrawHeader();

            _scrollPos = EditorGUILayout.BeginScrollView(
                _scrollPos,
                alwaysShowHorizontal: false,
                alwaysShowVertical: false,
                horizontalScrollbar: GUIStyle.none,
                verticalScrollbar: GUI.skin.verticalScrollbar,
                background: GUIStyle.none);

            try
            {
                BeginSectionCard();
                DrawAvatarPicker();
                EndSectionCard();

                if (_selectedAvatar != null)
                {
                    EditorGUILayout.Space(SectionGap);

                    BeginSectionCard();
                    DrawSettings();
                    EndSectionCard();

                    SectionSeparator();

                    BeginSectionCard();
                    DrawIconSettingsSection();
                    EndSectionCard();

                    SectionSeparator();

                    BeginSectionCard();
                    DrawCustomizeSection();
                    EndSectionCard();

                    SectionSeparator();

                    BeginSectionCard();
                    DrawStatus();
                    EndSectionCard();

                    EditorGUILayout.Space(SectionGap);

                    BeginSectionCard();
                    DrawActionButton();
                    EndSectionCard();
                }

                EditorGUILayout.Space(SectionGap);
            }
            catch (ExitGUIException) { throw; }
            catch (System.Exception ex)
            {
                // Swallow mid-draw exceptions so EndScrollView always runs.
                // The exception is logged so it's not silently lost.
                // Log only on Layout events to avoid flooding during Repaint passes.
                if (Event.current.type == EventType.Layout)
                    Debug.LogException(ex);
            }
            finally
            {
                EditorGUILayout.EndScrollView();
                ProcessQueuedVisibleAutomationAction();
                _smokePresentationCallbacks?.Refresh();
            }
        }

        private ASMLiteWindowSmokeCallbacks SmokePresentationCallbacks
        {
            get
            {
                if (_smokePresentationCallbacks == null)
                {
                    if (SmokePresentationFactory == null)
                        throw new InvalidOperationException("Visible automation requires the optional ASM-Lite smoke host.");
                    _smokePresentationCallbacks = SmokePresentationFactory(this);
                }
                return _smokePresentationCallbacks;
            }
        }

        internal VisibleAutomationOverlayHostSnapshot GetVisibleAutomationOverlayHostSnapshotForTesting()
            => SmokePresentationCallbacks.GetHostSnapshot();

        internal VisibleAutomationExternalOverlayStateDocument GetVisibleAutomationExternalOverlayStateForTesting()
            => SmokePresentationCallbacks.ReadExternalState();

        internal bool TryConsumeVisibleAutomationExternalOverlayAcknowledgementForTesting()
            => SmokePresentationCallbacks.ConsumeExternalAcknowledgement();

        internal void ShowVisibleAutomationCompletionReview(string title = null, string message = null)
            => SmokePresentationCallbacks.ShowCompletionReview(title, message);

        internal void AcknowledgeVisibleAutomationCompletionReview()
            => SmokePresentationCallbacks.AcknowledgeCompletionReview();

        internal bool IsVisibleAutomationCompletionReviewVisibleForAutomation()
            => _smokePresentationCallbacks?.IsCompletionReviewVisible() ?? false;

        internal bool WasVisibleAutomationCompletionReviewAcknowledgedForAutomation()
            => _smokePresentationCallbacks?.WasCompletionReviewAcknowledged() ?? false;

        private void ProcessQueuedVisibleAutomationAction()
        {
            if (!_queuedVisibleAutomationAction.HasValue)
                return;

            if (Event.current.type == EventType.Repaint)
                ScheduleQueuedVisibleAutomationAction();
        }

        private void ScheduleQueuedVisibleAutomationAction()
        {
            if (!_queuedVisibleAutomationAction.HasValue || _queuedVisibleAutomationDispatchPending)
                return;

            _queuedVisibleAutomationDispatchPending = true;
            EditorApplication.delayCall += ExecuteQueuedVisibleAutomationAction;
        }

        private void ExecuteQueuedVisibleAutomationAction()
        {
            _queuedVisibleAutomationDispatchPending = false;

            if (this == null || !_queuedVisibleAutomationAction.HasValue)
                return;

            var queuedAction = _queuedVisibleAutomationAction.Value;
            var queuedAvatar = _queuedVisibleAutomationAvatar;
            _queuedVisibleAutomationAction = null;
            _queuedVisibleAutomationAvatar = null;

            if (queuedAvatar != null && queuedAvatar != _selectedAvatar)
            {
                _selectedAvatar = queuedAvatar;
                Selection.activeGameObject = queuedAvatar.gameObject;
                InvalidateCachedEditorState(resetDiscoveredParamCount: true);
            }

            var component = GetOrRefreshComponent();
            var toolState = GetOrRefreshToolState(component);
            var hierarchy = BuildActionHierarchyContract(toolState, component != null, _showAdvancedActions, GetParameterBudget(component));
            if (!hierarchy.TryGetDescriptor(queuedAction, out var descriptor))
            {
                Debug.LogWarning($"[ASM-Lite] Visible automation skipped unavailable action '{queuedAction}' for current tool state '{toolState}'.");
                return;
            }

            ExecuteVisibleAutomationAction(descriptor);
        }

        private void ExecuteVisibleAutomationAction(AsmLiteWindowActionDescriptor descriptor)
        {
            if (!descriptor.SupportsVisibleAutomation)
            {
                Debug.LogWarning($"[ASM-Lite] Visible automation does not support queued action '{descriptor.Action}'.");
                return;
            }

            if (!descriptor.IsEnabled)
            {
                Debug.LogWarning($"[ASM-Lite] Visible automation skipped disabled action '{descriptor.Action}'.");
                return;
            }

            switch (descriptor.Execution)
            {
                case AsmLiteWindowActionExecution.AddPrefab:
                    AddPrefabForAutomation();
                    break;
                case AsmLiteWindowActionExecution.Rebuild:
                    RebuildForAutomation();
                    break;
                case AsmLiteWindowActionExecution.ReturnToPackageManaged:
                    ReturnToPackageManagedForAutomation();
                    break;
                case AsmLiteWindowActionExecution.Detach:
                    DetachForAutomation();
                    break;
                case AsmLiteWindowActionExecution.Vendorize:
                    VendorizeForAutomation();
                    break;
                default:
                    Debug.LogWarning($"[ASM-Lite] Visible automation does not support queued action '{descriptor.Action}'.");
                    break;
            }
        }

        // ── Sections ──────────────────────────────────────────────────────────

        /// <summary>
        /// Draws a subtle 1px horizontal rule between sections.
        /// Provides visual boundary (ux-common-region-boundaries) without heavy chrome.
        /// </summary>
        private static void SectionSeparator()
        {
            GUILayoutUtility.GetRect(1f, SectionGap * 0.5f, GUILayout.ExpandWidth(true));
            Rect lineRect = GUILayoutUtility.GetRect(1f, 1f, GUILayout.ExpandWidth(true));
            GUILayoutUtility.GetRect(1f, SectionGap * 0.5f, GUILayout.ExpandWidth(true));

            if (Event.current.type == EventType.Repaint)
                EditorGUI.DrawRect(lineRect, s_separatorColor);
        }

        private void EnsureSectionStyles()
        {
            if (_sectionCardStyle == null)
            {
                _sectionCardStyle = new GUIStyle(EditorStyles.helpBox)
                {
                    padding = new RectOffset(12, 12, 10, 12),
                    margin = new RectOffset(0, 0, 0, 0),
                    stretchWidth = true,
                };
            }

            if (_sectionContentStyle == null)
            {
                _sectionContentStyle = new GUIStyle()
                {
                    padding = new RectOffset(0, 0, 0, 0),
                    margin = new RectOffset(0, 0, 0, 0),
                    stretchWidth = true,
                };
            }
        }

        private void BeginSectionCard()
        {
            EnsureSectionStyles();

            EditorGUILayout.BeginVertical(_sectionCardStyle);

            Rect accentRect = GUILayoutUtility.GetRect(0f, 4f, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(accentRect, s_sectionTintColor);
                EditorGUI.DrawRect(new Rect(accentRect.x, accentRect.y, accentRect.width, 1f), s_sectionBorderColor);
            }

            EditorGUILayout.Space(4);
            EditorGUILayout.BeginVertical(_sectionContentStyle);
        }

        private static void EndSectionCard()
        {
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndVertical();
        }

        private void DrawHeader()
        {
            // Load banner texture once: null after domain reload until first draw.
            if (_bannerTexture == null)
                _bannerTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(BannerPath);

            if (_bannerTexture != null)
            {
                float aspect = (float)_bannerTexture.width / _bannerTexture.height;
                float availableWidth = EditorGUIUtility.currentViewWidth;
                float drawWidth = Mathf.Min(availableWidth, BannerMaxDrawWidth);
                float drawX = Mathf.Max(0f, (availableWidth - drawWidth) * 0.5f);
                float bannerHeight = Mathf.Round(drawWidth / aspect);

                // Draw at the top with a capped width so very wide editor windows don't let
                // the banner dominate the whole viewport.
                GUI.DrawTexture(
                    new Rect(drawX, 0f, drawWidth, bannerHeight),
                    _bannerTexture,
                    ScaleMode.StretchToFill,
                    alphaBlend: true);

                // Consume the height in the layout system so content below doesn't overlap.
                GUILayout.Space(bannerHeight + 4f);
            }
            else
            {
                // Fallback when banner hasn't been imported yet.
                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField(".Staples. ASM-Lite", EditorStyles.boldLabel);
                EditorGUILayout.LabelField("Avatar Settings Manager: Lite Edition", EditorStyles.miniLabel);
            }
        }

        private void DrawAvatarPicker()
        {
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Avatar", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(
                "Choose the avatar root you want to inspect and configure.",
                EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.Space(4);

            var newAvatar = (VRCAvatarDescriptor)EditorGUILayout.ObjectField(
                label:             "Avatar Root",
                obj:               _selectedAvatar,
                objType:           typeof(VRCAvatarDescriptor),
                allowSceneObjects: true);

            if (newAvatar != _selectedAvatar)
            {
                _selectedAvatar = newAvatar;
                InvalidateCachedEditorState(resetDiscoveredParamCount: true);

                if (_selectedAvatar != null)
                    SyncPendingSlotCountFromAvatar();

                Repaint();
            }

            if (_selectedAvatar == null)
            {
                EditorGUILayout.HelpBox(
                    "Select your avatar in the Hierarchy (the object with a VRC Avatar Descriptor) to begin.",
                    MessageType.Info);
            }
        }

        private void DrawSettings()
        {
            EditorGUILayout.LabelField("Settings", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(
                "Set the preset count first. Everything else adapts around that choice.",
                EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.Space(4);

            var component = GetOrRefreshComponent();

            // Use the Unity-aware null check (operator bool): a C# != null check
            // passes for destroyed UnityEngine.Objects, which would throw on field access.
            if (component)
            {
                // Prefab is present: slot count still editable, but a rebuild
                // is needed to apply changes to the generated assets.
                int newSlot = EditorGUILayout.IntSlider(
                    s_slotCountLabelActive,
                    component.slotCount, 1, 8);

                if (newSlot != component.slotCount)
                {
                    Undo.RecordObject(component, "Change ASM-Lite Slot Count");
                    component.slotCount = newSlot;
                    EditorUtility.SetDirty(component);
                }

                EditorGUILayout.HelpBox(
                    ChangedPresetCountHelpText,
                    MessageType.None);
            }
            else
            {
                // No prefab yet: user can configure before adding.
                _pendingSlotCount = EditorGUILayout.IntSlider(
                    s_slotCountLabelPending,
                    _pendingSlotCount, 1, 8);
            }


        }

        private void DrawIconSettingsSection()
        {
            EditorGUILayout.LabelField("Icon Settings", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(
                "Tune slot icon behavior here. The preview below stays as the source of truth for how the menu will look.",
                EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.Space(6);

            var component = GetOrRefreshComponent();

            // Icon mode stays directly under section title.
            DrawIconMode(component);

            EditorGUILayout.Space(8);
            DrawWheelPreview();
        }

        private void SetComponentBool(ASMLiteComponent component, string undoLabel, ref bool target, bool value)
        {
            if (target == value)
                return;

            Undo.RecordObject(component, undoLabel);
            target = value;
            EditorUtility.SetDirty(component);
        }

        private void SetComponentTexture(ASMLiteComponent component, string undoLabel, ref Texture2D target, Texture2D value)
        {
            if (target == value)
                return;

            Undo.RecordObject(component, undoLabel);
            target = value;
            EditorUtility.SetDirty(component);
        }

        private void SetComponentString(ASMLiteComponent component, string undoLabel, ref string target, string value)
        {
            string normalized = NormalizeOptionalString(value);
            if (string.Equals(target, normalized, StringComparison.Ordinal))
                return;

            Undo.RecordObject(component, undoLabel);
            target = normalized;
            EditorUtility.SetDirty(component);
        }

        private void SetComponentRawString(ASMLiteComponent component, string undoLabel, ref string target, string value)
        {
            if (string.Equals(target, value, StringComparison.Ordinal))
                return;

            Undo.RecordObject(component, undoLabel);
            target = value ?? string.Empty;
            EditorUtility.SetDirty(component);
        }

        private void SetComponentStringArray(ASMLiteComponent component, string undoLabel, ref string[] target, string[] value)
        {
            string[] next = value ?? Array.Empty<string>();
            string[] current = target ?? Array.Empty<string>();

            if (current.Length == next.Length)
            {
                bool equal = true;
                for (int i = 0; i < current.Length; i++)
                {
                    if (!string.Equals(current[i], next[i], StringComparison.Ordinal))
                    {
                        equal = false;
                        break;
                    }
                }

                if (equal)
                    return;
            }

            Undo.RecordObject(component, undoLabel);
            target = CloneStrings(next);
            EditorUtility.SetDirty(component);
        }

        private static string DrawTextFieldWithFocusCue(string label, string value, string controlName)
        {
            Rect rect = EditorGUILayout.GetControlRect();
            int id = GUIUtility.GetControlID(FocusType.Keyboard, rect);
            Rect fieldRect = EditorGUI.PrefixLabel(rect, id, new GUIContent(label));

            GUI.SetNextControlName(controlName);
            return ShouldDelayTextFieldCommit(controlName)
                ? EditorGUI.DelayedTextField(fieldRect, value ?? string.Empty)
                : EditorGUI.TextField(fieldRect, value ?? string.Empty);
        }

        private static bool ShouldDelayTextFieldCommit(string controlName)
        {
            // Keep all customization text fields on the immediate IMGUI path.
            // DelayedTextField has been regressing visible caret and selection
            // rendering after focus moves between custom name inputs and the
            // install-path tree, even though the fields remain editable.
            return false;
        }

        private static bool ShouldRenderWheelPreview(EventType eventType)
        {
            return eventType == EventType.Repaint;
        }

        private static bool ShouldDeferImmediateInstallPathRefresh(string contextLabel)
        {
            if (string.IsNullOrEmpty(contextLabel))
                return false;

            return string.Equals(contextLabel, "Customize Toggle", StringComparison.Ordinal)
                || string.Equals(contextLabel, "Customize Text", StringComparison.Ordinal)
                || string.Equals(contextLabel, "Customize Tree", StringComparison.Ordinal);
        }

        private static bool IsNamedTextFieldFocused(string controlName)
        {
            return string.Equals(GUI.GetNameOfFocusedControl(), controlName, StringComparison.Ordinal);
        }

        private void CommitDraftRawStringIfBlurred(ASMLiteComponent component, string controlName, string undoLabel, ref string target, string draftValue)
        {
            if (component == null || IsNamedTextFieldFocused(controlName))
                return;

            SetComponentRawString(component, undoLabel, ref target, draftValue ?? string.Empty);
        }

        private void CommitDraftStringIfBlurred(ASMLiteComponent component, string controlName, string undoLabel, ref string target, string draftValue)
        {
            if (component == null || IsNamedTextFieldFocused(controlName))
                return;

            SetComponentString(component, undoLabel, ref target, draftValue);
        }

        private void CommitDraftStringArrayIfBlurred(ASMLiteComponent component, string[] controlNames, string undoLabel, ref string[] target, string[] draftValue)
        {
            if (component == null)
                return;

            if (controlNames != null)
            {
                for (int i = 0; i < controlNames.Length; i++)
                {
                    if (IsNamedTextFieldFocused(controlNames[i]))
                        return;
                }
            }

            SetComponentStringArray(component, undoLabel, ref target, draftValue);
        }

        private void CommitInstallPathDraftIfBlurred(ASMLiteComponent component)
        {
            if (component == null)
                return;

            CommitDraftStringIfBlurred(component, "asm_install_path", "Change ASM-Lite Install Path", ref component.customInstallPath, _pendingCustomInstallPath);
        }

        private static string ResolveVisibleInstallPathDraft(ASMLiteComponent component, string pendingDraft, bool isFocused)
        {
            if (component == null || isFocused)
                return NormalizeOptionalString(pendingDraft);

            return NormalizeOptionalString(component.customInstallPath);
        }

        private void SetComponentExcludedNames(ASMLiteComponent component, string undoLabel, string[] value)
        {
            if (component.excludedParameterNames != null && component.excludedParameterNames.SequenceEqual(value, StringComparer.Ordinal))
                return;

            Undo.RecordObject(component, undoLabel);
            component.excludedParameterNames = value.ToArray();
            EditorUtility.SetDirty(component);
        }

        private string ResolveEffectiveRootNameForPreview(ASMLiteComponent component)
        {
            return component
                ? ASMLiteBuilder.ResolveEffectiveRootControlName(component)
                : (_pendingUseCustomRootName && !string.IsNullOrWhiteSpace(_pendingCustomRootName)
                    ? NormalizeOptionalString(_pendingCustomRootName)
                    : ASMLiteBuilder.DefaultRootControlName);
        }

        private string[] ResolveEffectiveActionLabelsForPreview(ASMLiteComponent component)
        {
            string save = component
                ? ASMLiteBuilder.ResolveEffectiveSaveLabel(component)
                : (_pendingUseCustomRootName && !string.IsNullOrWhiteSpace(_pendingCustomSaveLabel)
                    ? NormalizeOptionalString(_pendingCustomSaveLabel)
                    : ASMLiteBuilder.DefaultSaveLabel);

            string load = component
                ? ASMLiteBuilder.ResolveEffectiveLoadLabel(component)
                : (_pendingUseCustomRootName && !string.IsNullOrWhiteSpace(_pendingCustomLoadLabel)
                    ? NormalizeOptionalString(_pendingCustomLoadLabel)
                    : ASMLiteBuilder.DefaultLoadLabel);

            string clear = component
                ? ASMLiteBuilder.ResolveEffectiveClearPresetLabel(component)
                : (_pendingUseCustomRootName && !string.IsNullOrWhiteSpace(_pendingCustomClearPresetLabel)
                    ? NormalizeOptionalString(_pendingCustomClearPresetLabel)
                    : ASMLiteBuilder.DefaultClearPresetLabel);

            return new[] { s_subWheelBackLabel, save, load, clear };
        }

        private string ResolveEffectivePendingPresetLabelForPreview(int presetIndex)
        {
            int slot = presetIndex + 1;
            if (!_pendingUseCustomRootName)
                return ASMLiteBuilder.DefaultPresetNameFormat.Replace("{slot}", slot.ToString(), StringComparison.OrdinalIgnoreCase).Trim();

            string[] presetNames = EnsureSizedStringArray(_pendingCustomPresetNames, Mathf.Max(_pendingSlotCount, slot));
            string candidate = presetIndex < presetNames.Length ? NormalizeOptionalString(presetNames[presetIndex]) : string.Empty;
            if (!string.IsNullOrWhiteSpace(candidate))
                return candidate;

            string legacyFormat = NormalizeOptionalString(_pendingCustomPresetNameFormat);
            if (!string.IsNullOrWhiteSpace(legacyFormat) && legacyFormat.IndexOf("{slot}", StringComparison.OrdinalIgnoreCase) >= 0)
                return legacyFormat.Replace("{slot}", slot.ToString(), StringComparison.OrdinalIgnoreCase).Trim();

            return ASMLiteBuilder.DefaultPresetNameFormat.Replace("{slot}", slot.ToString(), StringComparison.OrdinalIgnoreCase).Trim();
        }

        private static ActionIconMode ResolvePreviewActionIconMode(
            ASMLiteComponent component,
            bool pendingUseCustomSlotIcons,
            ActionIconMode pendingActionIconMode)
        {
            if (component)
                return component.useCustomSlotIcons ? component.actionIconMode : ActionIconMode.Default;

            return pendingUseCustomSlotIcons ? pendingActionIconMode : ActionIconMode.Default;
        }

        private void DrawCustomizeSection()
        {
            EditorGUILayout.LabelField("Customize", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Everything here is optional. If you leave these toggles off, ASM-Lite keeps its default look and behavior.",
                MessageType.None);
            EditorGUILayout.Space(6);

            var component = GetOrRefreshComponent();

            EditorGUILayout.BeginVertical("box");
            try
            {
                bool useCustomSlotIcons = component ? component.useCustomSlotIcons : _pendingUseCustomSlotIcons;
                bool newUseCustomSlotIcons = EditorGUILayout.ToggleLeft("Use custom icons", useCustomSlotIcons);
                if (component)
                {
                    SetComponentBool(component, "Toggle ASM-Lite Custom Slot Icons", ref component.useCustomSlotIcons, newUseCustomSlotIcons);

                    if (!newUseCustomSlotIcons && component.actionIconMode != ActionIconMode.Default)
                    {
                        Undo.RecordObject(component, "Disable ASM-Lite Custom Action Icons");
                        component.actionIconMode = ActionIconMode.Default;
                        EditorUtility.SetDirty(component);
                    }
                }
                else
                {
                    _pendingUseCustomSlotIcons = newUseCustomSlotIcons;
                    if (!newUseCustomSlotIcons)
                        _pendingActionIconMode = ActionIconMode.Default;
                }

                if (newUseCustomSlotIcons)
                {
                    EditorGUILayout.BeginVertical("box");

                    _iconsRootFoldout = EditorGUILayout.Foldout(_iconsRootFoldout, "Root Icon", true);
                    if (_iconsRootFoldout)
                    {
                        EditorGUI.indentLevel++;
                        DrawRootIconSettings(component);
                        EditorGUI.indentLevel--;
                    }

                    EditorGUILayout.Space(4);
                    _iconsActionFoldout = EditorGUILayout.Foldout(_iconsActionFoldout, "Action Icons", true);
                    if (_iconsActionFoldout)
                    {
                        EditorGUI.indentLevel++;
                        DrawActionIcons(component);
                        EditorGUI.indentLevel--;
                    }

                    EditorGUILayout.Space(4);
                    _iconsSlotFoldout = EditorGUILayout.Foldout(_iconsSlotFoldout, PresetIconsFoldoutTitle, true);
                    if (_iconsSlotFoldout)
                    {
                        EditorGUI.indentLevel++;
                        DrawSlotIconSelectors(component);
                        EditorGUI.indentLevel--;
                    }

                    EditorGUILayout.EndVertical();
                }

                EditorGUILayout.Space(6);
                bool useCustomRootName = component ? component.useCustomRootName : _pendingUseCustomRootName;
                bool newUseCustomRootName = EditorGUILayout.ToggleLeft("Use custom name", useCustomRootName);
                if (component)
                    SetComponentBool(component, "Toggle ASM-Lite Custom Menu Names", ref component.useCustomRootName, newUseCustomRootName);
                else
                    _pendingUseCustomRootName = newUseCustomRootName;

                if (newUseCustomRootName)
                {
                    int nameSlotCount = component ? component.slotCount : _pendingSlotCount;

                    // ── Root Menu Name ───────────────────────────────────────────────
                    EditorGUILayout.Space(4);
                    EditorGUILayout.LabelField(NamingSectionRootHeader, EditorStyles.miniBoldLabel);
                    EditorGUI.indentLevel++;

                    if (component)
                    {
                        _pendingCustomRootName = DrawTextFieldWithFocusCue(RootMenuFieldLabel, _pendingCustomRootName, "asm_name_root") ?? string.Empty;
                        CommitDraftRawStringIfBlurred(component, "asm_name_root", "Change ASM-Lite Root Menu Name", ref component.customRootName, _pendingCustomRootName);
                    }
                    else
                    {
                        _pendingCustomRootName = DrawTextFieldWithFocusCue(RootMenuFieldLabel, _pendingCustomRootName, "asm_name_root_pending") ?? string.Empty;
                    }

                    EditorGUI.indentLevel--;

                    // ── Preset Names ────────────────────────────────────────────────
                    EditorGUILayout.Space(4);
                    EditorGUILayout.LabelField(NamingSectionPresetHeader, EditorStyles.miniBoldLabel);
                    EditorGUI.indentLevel++;

                    if (component)
                    {
                        _pendingCustomPresetNames = EnsureSizedStringArray(_pendingCustomPresetNames, nameSlotCount);
                        string[] controlNames = new string[nameSlotCount];
                        for (int i = 0; i < nameSlotCount; i++)
                        {
                            string controlName = $"asm_name_preset_{i + 1}";
                            controlNames[i] = controlName;
                            _pendingCustomPresetNames[i] = DrawTextFieldWithFocusCue(string.Format(PresetNameLabelFormat, i + 1), _pendingCustomPresetNames[i], controlName) ?? string.Empty;
                        }

                        CommitDraftStringArrayIfBlurred(component, controlNames, "Change ASM-Lite Preset Name", ref component.customPresetNames, _pendingCustomPresetNames);
                    }
                    else
                    {
                        _pendingCustomPresetNames = EnsureSizedStringArray(_pendingCustomPresetNames, nameSlotCount);
                        for (int i = 0; i < nameSlotCount; i++)
                        {
                            _pendingCustomPresetNames[i] = DrawTextFieldWithFocusCue(string.Format(PresetNameLabelFormat, i + 1), _pendingCustomPresetNames[i], $"asm_name_preset_pending_{i + 1}") ?? string.Empty;
                        }
                    }

                    EditorGUI.indentLevel--;

                    // ── Action Labels ───────────────────────────────────────────────
                    EditorGUILayout.Space(4);
                    EditorGUILayout.LabelField(NamingSectionActionHeader, EditorStyles.miniBoldLabel);
                    EditorGUI.indentLevel++;

                    if (component)
                    {
                        _pendingCustomSaveLabel = DrawTextFieldWithFocusCue(SaveFieldLabel, _pendingCustomSaveLabel, "asm_name_save") ?? string.Empty;
                        CommitDraftRawStringIfBlurred(component, "asm_name_save", "Change ASM-Lite Save Label", ref component.customSaveLabel, _pendingCustomSaveLabel);

                        _pendingCustomLoadLabel = DrawTextFieldWithFocusCue(LoadFieldLabel, _pendingCustomLoadLabel, "asm_name_load") ?? string.Empty;
                        CommitDraftRawStringIfBlurred(component, "asm_name_load", "Change ASM-Lite Load Label", ref component.customLoadLabel, _pendingCustomLoadLabel);

                        _pendingCustomClearPresetLabel = DrawTextFieldWithFocusCue(ClearPresetLabel, _pendingCustomClearPresetLabel, "asm_name_clear") ?? string.Empty;
                        CommitDraftRawStringIfBlurred(component, "asm_name_clear", "Change ASM-Lite Clear Preset Label", ref component.customClearPresetLabel, _pendingCustomClearPresetLabel);

                        _pendingCustomConfirmLabel = DrawTextFieldWithFocusCue(ConfirmFieldLabel, _pendingCustomConfirmLabel, "asm_name_confirm") ?? string.Empty;
                        CommitDraftRawStringIfBlurred(component, "asm_name_confirm", "Change ASM-Lite Confirm Label", ref component.customConfirmLabel, _pendingCustomConfirmLabel);
                    }
                    else
                    {
                        _pendingCustomSaveLabel = DrawTextFieldWithFocusCue(SaveFieldLabel, _pendingCustomSaveLabel, "asm_name_save_pending") ?? string.Empty;
                        _pendingCustomLoadLabel = DrawTextFieldWithFocusCue(LoadFieldLabel, _pendingCustomLoadLabel, "asm_name_load_pending") ?? string.Empty;
                        _pendingCustomClearPresetLabel = DrawTextFieldWithFocusCue(ClearPresetLabel, _pendingCustomClearPresetLabel, "asm_name_clear_pending") ?? string.Empty;
                        _pendingCustomConfirmLabel = DrawTextFieldWithFocusCue(ConfirmFieldLabel, _pendingCustomConfirmLabel, "asm_name_confirm_pending") ?? string.Empty;
                    }

                    EditorGUI.indentLevel--;

                    EditorGUILayout.Space(4);
                    EditorGUILayout.HelpBox(
                        NameFallbackGuidanceText,
                        MessageType.None);
                }

                EditorGUILayout.Space(6);

                bool useCustomInstallPath = component ? component.useCustomInstallPath : _pendingUseCustomInstallPath;
                bool newUseCustomInstallPath = EditorGUILayout.ToggleLeft("Use custom install path", useCustomInstallPath);
                if (component)
                {
                    bool installToggleChanged = component.useCustomInstallPath != newUseCustomInstallPath;
                    SetComponentBool(component, "Toggle ASM-Lite Custom Install Path", ref component.useCustomInstallPath, newUseCustomInstallPath);
                    if (installToggleChanged)
                        TryRefreshInstallPathPrefix(component, "Customize Toggle");
                }
                else
                {
                    _pendingUseCustomInstallPath = newUseCustomInstallPath;
                }

                if (newUseCustomInstallPath)
                {
                    bool installPathFocused = IsNamedTextFieldFocused("asm_install_path");
                    string currentInstallPath = ResolveVisibleInstallPathDraft(component, _pendingCustomInstallPath, installPathFocused);

                    EditorGUI.BeginChangeCheck();
                    string newInstallPath = DrawTextFieldWithFocusCue("Install Path", currentInstallPath, "asm_install_path");
                    if (EditorGUI.EndChangeCheck())
                        _pendingCustomInstallPath = NormalizeOptionalString(newInstallPath);

                    CommitInstallPathDraftIfBlurred(component);
                    if (component && !installPathFocused)
                        TryRefreshInstallPathPrefix(component, "Customize Text");

                    DrawInstallPathTree(component);
                }

                EditorGUILayout.Space(6);

                bool includeEmotes = EditorGUILayout.ToggleLeft(
                    new GUIContent("Back up GoGo Loco emote controls",
                        "Go/Float and Go/VRCEmote normally stay under GoGo Loco’s control. Including them can interrupt emotes on Load or Reset."),
                    IncludeEmotes(component));
                if (component)
                    SetComponentBool(component, "Change ASM-Lite emote backup", ref component.includeGoGoLocoEmoteParameters, includeEmotes);
                else
                    _customizationDraft.IncludeGoGoLocoEmoteParameters = includeEmotes;

                bool useParameterExclusions = component ? component.useParameterExclusions : _pendingUseParameterExclusions;
                bool newUseParameterExclusions = EditorGUILayout.ToggleLeft("Customize parameter backup", useParameterExclusions);
                if (component)
                    SetComponentBool(component, "Toggle ASM-Lite Parameter Backup Customization", ref component.useParameterExclusions, newUseParameterExclusions);
                else
                    _pendingUseParameterExclusions = newUseParameterExclusions;

                if (newUseParameterExclusions)
                    DrawParameterChecklist(component);
            }
            finally
            {
                EditorGUILayout.EndVertical();
            }
        }

        private void ApplyInstallPathSelection(ASMLiteComponent component, string selectedPath)
        {
            string normalized = NormalizeInstallPath(selectedPath);
            _pendingCustomInstallPath = normalized;

            if (component)
            {
                bool enableToggle = !string.IsNullOrEmpty(normalized) && !component.useCustomInstallPath;

                if (enableToggle)
                    SetComponentBool(component, "Toggle ASM-Lite Custom Install Path", ref component.useCustomInstallPath, true);

                SetComponentString(component, "Change ASM-Lite Install Path", ref component.customInstallPath, normalized);
                // Defer live VRCFury install-prefix refresh until Bake/Build.
                // Immediate Customize-time refreshes can trip VRCFury editor debug
                // rebuild paths before a safe anim object context is available.
                TryRefreshInstallPathPrefix(component, "Customize Tree");
            }
            else
            {
                if (!string.IsNullOrEmpty(normalized))
                    _pendingUseCustomInstallPath = true;
            }
        }

        private static void TryRefreshInstallPathPrefix(ASMLiteComponent component, string contextLabel)
        {
            if (component == null)
                return;

            if (ShouldDeferImmediateInstallPathRefresh(contextLabel))
                return;

            if (!TryRefreshLiveInstallPathPrefix(component, contextLabel))
            {
                Debug.LogWarning($"[ASM-Lite] {contextLabel}: Install-path update did not refresh live FullController menu prefix immediately. Rebuild/upload will retry.");
            }
        }

        private static string[] GetBackableParameterNames(
            VRCAvatarDescriptor avatar,
            (ASMLiteToggleNameBroker.ToggleCandidate Candidate, string Name)[] plannedToggles,
            bool includeEmotes)
        {
            var sources = ASMLiteBuilder.DiscoverSources(avatar, avatar?.expressionParameters?.parameters, plannedToggles);
            var names = new HashSet<string>(sources.Select(p => p.name), StringComparer.Ordinal);
            // Display a single row for an original key replaced by its planned global.
            foreach (var (candidate, _) in plannedToggles)
            {
                if (!string.IsNullOrWhiteSpace(candidate.GlobalParam))
                    names.Remove(candidate.GlobalParam);
            }

            foreach (var (_, name) in plannedToggles)
                names.Add(name);

            // If both sides of a broker mapping are present, show only the
            // original discovered parameter in the checklist and keep the
            // deterministic ASM_VF_* side hidden.
            var mappings = ASMLiteToggleNameBroker.GetLatestGlobalParamMappings();
            if (mappings != null && mappings.Length > 0)
            {
                for (int i = 0; i < mappings.Length; i++)
                {
                    var mapping = mappings[i];
                    if (string.IsNullOrWhiteSpace(mapping.OriginalGlobalParam)
                        || string.IsNullOrWhiteSpace(mapping.AssignedGlobalParam))
                        continue;

                    if (names.Contains(mapping.OriginalGlobalParam)
                        && names.Contains(mapping.AssignedGlobalParam))
                    {
                        names.Remove(mapping.AssignedGlobalParam);
                    }
                }
            }

            if (!includeEmotes)
                names.RemoveWhere(ASMLiteBuilder.IsGoGoLocoEmoteControl);

            return names
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ThenBy(n => n, StringComparer.Ordinal)
                .ToArray();
        }


        private void DrawStatus()
        {
            EditorGUILayout.LabelField("Status", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(
                "Use this section to confirm whether the avatar is attached, baked-only, or vendorized before taking action.",
                EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.Space(4);

            var component = GetOrRefreshComponent();
            bool hasComponent = component;
            var toolState = GetOrRefreshToolState(component);

            var budget = GetDisplayParameterBudget(component);
            bool parameterImportPending = hasComponent && !budget.Readable;
            int? backedUpCount = hasComponent && budget.Readable ? budget.SelectedCount : (int?)null;

            bool hasToggleBrokerReport = ASMLiteToggleNameBroker.TryGetLatestEnrollmentReport(out var toggleBrokerReport);
            var snapshot = BuildStatusPanelSnapshot(new StatusPanelSnapshotInput(
                toolState,
                hasComponent,
                component != null ? component.slotCount : 0,
                _discoveredParamCount,
                backedUpCount,
                parameterImportPending,
                hasToggleBrokerReport,
                toggleBrokerReport.PreReservedNameCount,
                toggleBrokerReport.PreflightCollisionAdjustments,
                toggleBrokerReport.CandidateCollisionAdjustments));

            EditorGUILayout.HelpBox(BuildCombinedStatusMessage(snapshot), ToMessageType(GetCombinedStatusSeverity(snapshot)));
            bool bakedOnly = !hasComponent && (toolState == ASMLiteInstallationState.Detached || toolState == ASMLiteInstallationState.Vendorized);
            if (bakedOnly)
            {
                var installed = ASMLiteBuilder.MeasureParameterBudget(_selectedAvatar.expressionParameters?.parameters);
                EditorGUILayout.LabelField(installed.Readable ? $"Currently baked: {installed.CountText}" : installed.Message,
                    EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.LabelField("Pending settings apply when you Return to Package Managed; they do not change the baked avatar yet.",
                    EditorStyles.wordWrappedMiniLabel);
            }
            if (budget.Readable)
            {
                string caption = bakedOnly ? "After Return to Package Managed" : "With these settings";
                EditorGUI.ProgressBar(EditorGUILayout.GetControlRect(false, 20),
                    Mathf.Clamp01((float)budget.Total / ASMLiteParameterBudget.Limit),
                    $"{caption}: {budget.CountText}");
                EditorGUILayout.LabelField($"Existing avatar {budget.OriginalCount:N0} + ASM-Lite additions {budget.Contribution:N0} = {budget.Total:N0} parameters",
                    EditorStyles.wordWrappedMiniLabel);
            }
            EditorGUILayout.HelpBox(budget.Message, budget.BlocksGeneration ? MessageType.Error
                : !budget.Complete || budget.Remaining == 0 ? MessageType.Warning : MessageType.Info);
        }

        private static string ResolveStatusCopy(ASMLiteInstallationState toolState, bool hasComponent)
        {
            switch (toolState)
            {
                case ASMLiteInstallationState.PackageManaged:
                    return StatusPackageManagedText;
                case ASMLiteInstallationState.Vendorized:
                    return hasComponent ? StatusVendorizedAttachedText : StatusVendorizedDetachedText;
                case ASMLiteInstallationState.Detached:
                    return StatusDetachedText;
                default:
                    return StatusNotInstalledText;
            }
        }

        private static MessageType ResolveStatusMessageType(ASMLiteInstallationState toolState)
        {
            return toolState == ASMLiteInstallationState.NotInstalled
                ? MessageType.None
                : MessageType.Info;
        }

        internal enum StatusDetailSeverity
        {
            Neutral,
            Info,
            Warning,
            Error,
        }

        internal readonly struct StatusDetailEntry
        {
            public StatusDetailEntry(string text, StatusDetailSeverity severity)
            {
                Text = text ?? string.Empty;
                Severity = severity;
            }

            public string Text { get; }
            public StatusDetailSeverity Severity { get; }
        }

        internal readonly struct StatusPanelSnapshotInput
        {
            public StatusPanelSnapshotInput(
                ASMLiteInstallationState toolState,
                bool hasComponent,
                int slotCount,
                int discoveredParamCount,
                int? backedUpCount,
                bool parameterImportPending,
                bool hasToggleBrokerReport,
                int toggleBrokerPreReservedNameCount,
                int toggleBrokerPreflightCollisionAdjustments,
                int toggleBrokerCandidateCollisionAdjustments)
            {
                ToolState = toolState;
                HasComponent = hasComponent;
                SlotCount = slotCount;
                DiscoveredParamCount = discoveredParamCount;
                BackedUpCount = backedUpCount;
                ParameterImportPending = parameterImportPending;
                HasToggleBrokerReport = hasToggleBrokerReport;
                ToggleBrokerPreReservedNameCount = toggleBrokerPreReservedNameCount;
                ToggleBrokerPreflightCollisionAdjustments = toggleBrokerPreflightCollisionAdjustments;
                ToggleBrokerCandidateCollisionAdjustments = toggleBrokerCandidateCollisionAdjustments;
            }

            public ASMLiteInstallationState ToolState { get; }
            public bool HasComponent { get; }
            public int SlotCount { get; }
            public int DiscoveredParamCount { get; }
            public int? BackedUpCount { get; }
            public bool ParameterImportPending { get; }
            public bool HasToggleBrokerReport { get; }
            public int ToggleBrokerPreReservedNameCount { get; }
            public int ToggleBrokerPreflightCollisionAdjustments { get; }
            public int ToggleBrokerCandidateCollisionAdjustments { get; }
        }

        internal readonly struct StatusPanelSnapshot
        {
            public StatusPanelSnapshot(string summaryText, StatusDetailSeverity summarySeverity, StatusDetailEntry[] detailEntries)
            {
                SummaryText = summaryText ?? string.Empty;
                SummarySeverity = summarySeverity;
                DetailEntries = detailEntries ?? Array.Empty<StatusDetailEntry>();
            }

            public string SummaryText { get; }
            public StatusDetailSeverity SummarySeverity { get; }
            public StatusDetailEntry[] DetailEntries { get; }
        }

        internal static StatusPanelSnapshot BuildStatusPanelSnapshot(StatusPanelSnapshotInput input)
        {
            var details = new List<StatusDetailEntry>();

            if (input.HasComponent)
            {
                details.Add(new StatusDetailEntry(AttachedComponentInfoText, StatusDetailSeverity.Info));

                if (input.ParameterImportPending)
                {
                    details.Add(new StatusDetailEntry(ParameterImportPendingWarningText, StatusDetailSeverity.Warning));
                }
                else if (input.BackedUpCount.HasValue)
                {
                    details.Add(new StatusDetailEntry(
                        string.Format(AttachedCountSummaryFormat, input.BackedUpCount.Value, input.SlotCount),
                        StatusDetailSeverity.Info));

                    if (input.DiscoveredParamCount < 0)
                    {
                        details.Add(new StatusDetailEntry(
                            DescriptorCountSourceText,
                            StatusDetailSeverity.Neutral));
                    }
                }
                else
                {
                    details.Add(new StatusDetailEntry(
                        MissingExpressionParametersWarningText,
                        StatusDetailSeverity.Warning));
                }

                if (input.HasToggleBrokerReport)
                {
                    int totalAdjustments = input.ToggleBrokerPreflightCollisionAdjustments + input.ToggleBrokerCandidateCollisionAdjustments;
                    if (totalAdjustments > 0)
                    {
                        details.Add(new StatusDetailEntry(
                            string.Format(
                                ToggleBrokerCollisionWarningFormat,
                                input.ToggleBrokerPreReservedNameCount,
                                input.ToggleBrokerPreflightCollisionAdjustments,
                                input.ToggleBrokerCandidateCollisionAdjustments),
                            StatusDetailSeverity.Warning));
                    }
                    else
                    {
                        details.Add(new StatusDetailEntry(
                            string.Format(ToggleBrokerNoCollisionInfoFormat, input.ToggleBrokerPreReservedNameCount),
                            StatusDetailSeverity.Neutral));
                    }
                }
            }
            else if (input.ToolState == ASMLiteInstallationState.Detached || input.ToolState == ASMLiteInstallationState.Vendorized)
            {
                details.Add(new StatusDetailEntry(DetachedOrVendorizedNoComponentText, StatusDetailSeverity.Info));
            }
            else if (input.ToolState == ASMLiteInstallationState.NotInstalled)
            {
                details.Add(new StatusDetailEntry(NotInstalledNoComponentText, StatusDetailSeverity.Warning));
            }

            var summarySeverity = ResolveStatusMessageType(input.ToolState) == MessageType.None
                ? StatusDetailSeverity.Neutral
                : StatusDetailSeverity.Info;

            return new StatusPanelSnapshot(
                ResolveStatusCopy(input.ToolState, input.HasComponent),
                summarySeverity,
                details.ToArray());
        }

        internal static string BuildCombinedStatusMessage(StatusPanelSnapshot snapshot)
        {
            var lines = new List<string>();

            if (!string.IsNullOrWhiteSpace(snapshot.SummaryText))
                lines.Add(snapshot.SummaryText.Trim());

            for (int i = 0; i < snapshot.DetailEntries.Length; i++)
            {
                string detailText = snapshot.DetailEntries[i].Text;
                if (!string.IsNullOrWhiteSpace(detailText))
                    lines.Add($"• {detailText.Trim()}");
            }

            return string.Join("\n", lines);
        }

        internal static StatusDetailSeverity GetCombinedStatusSeverity(StatusPanelSnapshot snapshot)
        {
            StatusDetailSeverity highest = snapshot.SummarySeverity;

            for (int i = 0; i < snapshot.DetailEntries.Length; i++)
            {
                if ((int)snapshot.DetailEntries[i].Severity > (int)highest)
                    highest = snapshot.DetailEntries[i].Severity;
            }

            return highest;
        }

        private static MessageType ToMessageType(StatusDetailSeverity severity)
        {
            switch (severity)
            {
                case StatusDetailSeverity.Info:
                    return MessageType.Info;
                case StatusDetailSeverity.Warning:
                    return MessageType.Warning;
                case StatusDetailSeverity.Error:
                    return MessageType.Error;
                default:
                    return MessageType.None;
            }
        }

        internal readonly struct TerminologySnapshot
        {
            public TerminologySnapshot(string[] alwaysVisibleCopy, string[] stateSpecificCopy)
            {
                AlwaysVisibleCopy = alwaysVisibleCopy ?? Array.Empty<string>();
                StateSpecificCopy = stateSpecificCopy ?? Array.Empty<string>();
            }

            public string[] AlwaysVisibleCopy { get; }
            public string[] StateSpecificCopy { get; }

            public IEnumerable<string> EnumerateAllCopy()
            {
                for (int i = 0; i < AlwaysVisibleCopy.Length; i++)
                    yield return AlwaysVisibleCopy[i];

                for (int i = 0; i < StateSpecificCopy.Length; i++)
                    yield return StateSpecificCopy[i];
            }
        }

        internal static TerminologySnapshot GetTerminologySnapshot(ASMLiteInstallationState toolState, bool hasComponent)
        {
            var alwaysVisible = new[]
            {
                s_slotCountLabelActive.text,
                s_slotCountLabelPending.text,
                s_slotCountLabelActive.tooltip,
                s_slotCountLabelPending.tooltip,
                ChangedPresetCountHelpText,
                SlotColorLegendHelpText,
                PreviewFlowSubtitle,
                PreviewMiddleDialTitle,
                PresetIconsFoldoutTitle,
                string.Format(PresetNameLabelFormat, 1),
                ClearPresetLabel,
                string.Format(PresetIconFieldLabelFormat, 1),
                ClearPresetIconFieldLabel,
                PresetIconOverridesHelpText,
                AttachedCountSummaryFormat,
                DetachDescriptionText,
            };

            var stateSpecific = new List<string>
            {
                ResolveStatusCopy(toolState, hasComponent),
            };

            if (toolState == ASMLiteInstallationState.Detached || toolState == ASMLiteInstallationState.Vendorized)
                stateSpecific.Add(DetachedOrVendorizedNoComponentText);

            if (toolState == ASMLiteInstallationState.NotInstalled)
                stateSpecific.Add(NotInstalledNoComponentText);

            return new TerminologySnapshot(alwaysVisible, stateSpecific.ToArray());
        }

        private void DrawActionButton()
        {
            var component = GetOrRefreshComponent();
            var toolState = GetOrRefreshToolState(component);
            var hierarchy = BuildActionHierarchyContract(toolState, component != null, _showAdvancedActions, GetDisplayParameterBudget(component));

            EditorGUILayout.BeginVertical("box");
            for (int i = 0; i < hierarchy.PrimaryDescriptors.Length; i++)
            {
                if (hierarchy.PrimaryDescriptors[i].IsVisible)
                    DrawActionControl(hierarchy.PrimaryDescriptors[i], component, toolState);
            }
            EditorGUILayout.EndVertical();

            if (!hierarchy.HasAdvancedActions)
                return;

            EditorGUILayout.Space(8f);
            EditorGUILayout.LabelField("Maintenance / Advanced", EditorStyles.miniBoldLabel);
            EditorGUILayout.Space(2f);

            EditorGUILayout.BeginVertical("box");
            _showAdvancedActions = EditorGUILayout.Foldout(_showAdvancedActions, "Advanced Actions", true);
            if (_showAdvancedActions)
            {
                EditorGUILayout.Space(6f);
                for (int i = 0; i < hierarchy.AdvancedDescriptors.Length; i++)
                {
                    if (hierarchy.AdvancedDescriptors[i].IsVisible)
                        DrawActionControl(hierarchy.AdvancedDescriptors[i], component, toolState);
                }
            }
            else
            {
                EditorGUILayout.LabelField(
                    "Maintenance and destructive actions stay hidden until you expand Advanced.",
                    EditorStyles.wordWrappedMiniLabel);
            }
            EditorGUILayout.EndVertical();
        }

        private void DrawActionControl(AsmLiteWindowActionDescriptor descriptor, ASMLiteComponent component, ASMLiteInstallationState toolState)
        {
            EditorGUI.BeginDisabledGroup(!descriptor.IsEnabled);
            try
            {
                switch (descriptor.Execution)
                {
                    case AsmLiteWindowActionExecution.AddPrefab:
                        if (GUILayout.Button(descriptor.Label, GUILayout.Height(40), GUILayout.ExpandWidth(true)))
                            EditorApplication.delayCall += () => AddPrefabToAvatar();
                        break;
                    case AsmLiteWindowActionExecution.Rebuild:
                        if (GUILayout.Button(descriptor.Label, GUILayout.Height(40), GUILayout.MinWidth(220), GUILayout.ExpandWidth(true)))
                        {
                            var captured = component;
                            EditorApplication.delayCall += () => BakeAssets(captured);
                        }
                        break;
                    case AsmLiteWindowActionExecution.ReturnToPackageManaged:
                        DrawReturnToPackageManagedAction(descriptor);
                        break;
                    case AsmLiteWindowActionExecution.RemovePrefab:
                        DrawRemovePrefabAction(descriptor, component);
                        break;
                    case AsmLiteWindowActionExecution.Detach:
                        DrawDetachAction(descriptor, component);
                        break;
                    case AsmLiteWindowActionExecution.Vendorize:
                        DrawVendorizeAction(descriptor, component, toolState);
                        break;
                }
            }
            finally
            {
                EditorGUI.EndDisabledGroup();
            }
        }

        private void DrawReturnToPackageManagedAction(AsmLiteWindowActionDescriptor descriptor)
        {
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField(descriptor.Heading, EditorStyles.boldLabel);
            EditorGUILayout.LabelField(descriptor.Description, EditorStyles.wordWrappedMiniLabel);
            float buttonHeight = descriptor.IsMaintenance ? 22f : 32f;
            if (GUILayout.Button(descriptor.Label, GUILayout.Height(buttonHeight), GUILayout.ExpandWidth(true)))
                EditorApplication.delayCall += () => ReturnToPackageManaged();
            EditorGUILayout.EndVertical();
        }

        private void DrawRemovePrefabAction(AsmLiteWindowActionDescriptor descriptor, ASMLiteComponent component)
        {
            var prevColor = GUI.color;
            GUI.color = new Color(1f, 0.45f, 0.45f);
            bool removeClicked = GUILayout.Button(descriptor.Label, GUILayout.Height(32), GUILayout.MinWidth(110));
            GUI.color = prevColor;
            if (!removeClicked)
                return;

            var confirmation = descriptor.Confirmation;
            bool confirm = !confirmation.Required || EditorUtility.DisplayDialog(
                confirmation.Title,
                confirmation.Message,
                confirmation.ConfirmLabel,
                confirmation.CancelLabel);

            if (confirm)
                EditorApplication.delayCall += () => RemovePrefab(component);
        }

        private void DrawDetachAction(AsmLiteWindowActionDescriptor descriptor, ASMLiteComponent component)
        {
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField(descriptor.Heading, EditorStyles.boldLabel);
            EditorGUILayout.LabelField(descriptor.Description, EditorStyles.wordWrappedMiniLabel);
            if (GUILayout.Button(descriptor.Label, GUILayout.Height(24)))
            {
                var captured = component;
                EditorApplication.delayCall += () => DetachAsmLite(captured, vendorizeToAssets: false);
            }
            EditorGUILayout.EndVertical();
        }

        private void DrawVendorizeAction(AsmLiteWindowActionDescriptor descriptor, ASMLiteComponent component, ASMLiteInstallationState toolState)
        {
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField(descriptor.Heading, EditorStyles.boldLabel);
            EditorGUILayout.LabelField(descriptor.Description, EditorStyles.wordWrappedMiniLabel);
            if (GUILayout.Button(descriptor.Label, GUILayout.Height(24)))
            {
                var captured = component;
                EditorApplication.delayCall += () => VendorizeAsmLite(captured);
            }

            if (toolState == ASMLiteInstallationState.Vendorized)
            {
                string currentVendorizedPath = NormalizeOptionalString(component.vendorizedGeneratedAssetsPath);
                if (string.IsNullOrWhiteSpace(currentVendorizedPath))
                    currentVendorizedPath = "(path pending sync)";

                EditorGUILayout.Space(2f);
                EditorGUILayout.LabelField("Current vendorized folder:", EditorStyles.miniBoldLabel);
                EditorGUILayout.SelectableLabel(currentVendorizedPath, EditorStyles.textField, GUILayout.Height(EditorGUIUtility.singleLineHeight));
            }
            EditorGUILayout.EndVertical();
        }

        // ── Logic ─────────────────────────────────────────────────────────────

        // Per-frame component cache: refreshed once per OnGUI call, not once per draw section.
        private int _lastRefreshFrame = -1;

        internal enum AsmLiteWindowAction
        {
            AddPrefab,
            Rebuild,
            ReturnToPackageManaged,
            RemovePrefab,
            Detach,
            Vendorize,
            ReturnAttachedVendorizedToPackageManaged,
        }

        internal readonly struct AsmLiteActionHierarchy
        {
            public AsmLiteActionHierarchy(AsmLiteWindowActionDescriptor[] descriptors, bool advancedDisclosureExpanded)
            {
                Descriptors = descriptors ?? Array.Empty<AsmLiteWindowActionDescriptor>();
                AdvancedDisclosureExpanded = advancedDisclosureExpanded;

                var primaryActions = new List<AsmLiteWindowAction>();
                var advancedActions = new List<AsmLiteWindowAction>();
                var primaryDescriptors = new List<AsmLiteWindowActionDescriptor>();
                var advancedDescriptors = new List<AsmLiteWindowActionDescriptor>();

                for (int i = 0; i < Descriptors.Length; i++)
                {
                    var descriptor = Descriptors[i];
                    if (descriptor.Group == AsmLiteWindowActionGroup.Primary)
                    {
                        primaryActions.Add(descriptor.Action);
                        primaryDescriptors.Add(descriptor);
                    }
                    else
                    {
                        advancedActions.Add(descriptor.Action);
                        advancedDescriptors.Add(descriptor);
                    }
                }

                PrimaryActions = primaryActions.ToArray();
                AdvancedActions = advancedActions.ToArray();
                PrimaryDescriptors = primaryDescriptors.ToArray();
                AdvancedDescriptors = advancedDescriptors.ToArray();
            }

            public AsmLiteWindowActionDescriptor[] Descriptors { get; }
            public AsmLiteWindowActionDescriptor[] PrimaryDescriptors { get; }
            public AsmLiteWindowActionDescriptor[] AdvancedDescriptors { get; }
            public AsmLiteWindowAction[] PrimaryActions { get; }
            public AsmLiteWindowAction[] AdvancedActions { get; }
            public bool AdvancedDisclosureExpanded { get; }
            public bool HasAdvancedActions => AdvancedDescriptors.Length > 0;

            public bool HasPrimaryAction(AsmLiteWindowAction action)
            {
                for (int i = 0; i < PrimaryDescriptors.Length; i++)
                {
                    if (PrimaryDescriptors[i].Action == action)
                        return true;
                }

                return false;
            }

            public bool HasAdvancedAction(AsmLiteWindowAction action)
            {
                for (int i = 0; i < AdvancedDescriptors.Length; i++)
                {
                    if (AdvancedDescriptors[i].Action == action)
                        return true;
                }

                return false;
            }

            public AsmLiteWindowActionDescriptor GetDescriptor(AsmLiteWindowAction action)
            {
                if (TryGetDescriptor(action, out var descriptor))
                    return descriptor;

                throw new ArgumentOutOfRangeException(nameof(action), action, "Action is not available in this hierarchy.");
            }

            public bool TryGetDescriptor(AsmLiteWindowAction action, out AsmLiteWindowActionDescriptor descriptor)
            {
                for (int i = 0; i < Descriptors.Length; i++)
                {
                    if (Descriptors[i].Action == action)
                    {
                        descriptor = Descriptors[i];
                        return true;
                    }
                }

                descriptor = default;
                return false;
            }
        }

        internal AsmLiteActionHierarchy GetActionHierarchyContract()
        {
            var component = GetOrRefreshComponent();
            var toolState = GetOrRefreshToolState(component);
            return BuildActionHierarchyContract(toolState, component != null, _showAdvancedActions, GetParameterBudget(component));
        }

        internal static AsmLiteActionHierarchy BuildActionHierarchyContract(ASMLiteInstallationState toolState, bool hasComponent, bool advancedDisclosureExpanded,
            ASMLiteParameterBudget? budget = null)
        {
            return AsmLiteWindowActionModel.Build(toolState, hasComponent, advancedDisclosureExpanded, budget);
        }

        internal ASMLiteParameterBudget GetDisplayParameterBudget(ASMLiteComponent component = null)
        {
            component = component != null ? component : GetOrRefreshComponent();
            int slots = component != null ? component.slotCount : _pendingSlotCount;
            bool useExclusions = component != null ? component.useParameterExclusions : _pendingUseParameterExclusions;
            string[] exclusions = (useExclusions
                ? component != null ? component.excludedParameterNames : _pendingExcludedParameterNames
                : null) ?? Array.Empty<string>();
            var parameters = _selectedAvatar != null ? _selectedAvatar.expressionParameters : null;
            var schema = parameters != null ? parameters.parameters : null;
            bool updating = EditorApplication.isUpdating;

            if (_cachedDisplayBudget.HasValue && _displayBudgetAvatar == _selectedAvatar
                && _displayBudgetComponent == component && _displayBudgetParameters == parameters
                && ReferenceEquals(_displayBudgetSchema, schema) && _displayBudgetSlotCount == slots
                && _displayBudgetUseExclusions == useExclusions && _displayBudgetIsUpdating == updating
                && _displayBudgetIncludeEmotes == IncludeEmotes(component)
                && _displayBudgetExclusions.SequenceEqual(exclusions, StringComparer.Ordinal))
                return _cachedDisplayBudget.Value;

            // Only drawing uses this cache. Generation and automation checks stay fresh.
            var budget = GetParameterBudget(component);
            _cachedDisplayBudget = budget.Readable ? budget : (ASMLiteParameterBudget?)null;
            _displayBudgetAvatar = _selectedAvatar;
            _displayBudgetComponent = component;
            _displayBudgetParameters = parameters;
            _displayBudgetSchema = schema;
            _displayBudgetSlotCount = slots;
            _displayBudgetUseExclusions = useExclusions;
            _displayBudgetIncludeEmotes = IncludeEmotes(component);
            _displayBudgetExclusions = CloneStrings(exclusions);
            _displayBudgetIsUpdating = updating;
            return budget;
        }

        internal ASMLiteParameterBudget GetParameterBudget(ASMLiteComponent component = null)
        {
            component = component != null ? component : GetOrRefreshComponent();
            try
            {
                return ASMLiteBuilder.CalculateParameterBudget(_selectedAvatar, component != null
                    ? ASMLiteMigrationContinuityService.CaptureCustomizationSnapshot(component) : CapturePendingCustomizationSnapshot());
            }
            catch (Exception exception)
            {
                return new ASMLiteParameterBudget(0, 0, false, $"Calculating… Parameter inputs are unreadable ({exception.GetType().Name}). Retry after import.");
            }
        }

        private bool CheckGenerationBudget(ASMLiteComponent component, bool showDialogs)
        {
            var diagnostic = GetParameterBudget(component).ToDiagnostic();
            if (diagnostic.Success) return true;
            Debug.LogError(diagnostic.ToLogString());
            if (showDialogs) EditorUtility.DisplayDialog("ASM-Lite: Parameter Budget", diagnostic.Message, "OK");
            return false;
        }

        internal static bool IsMaintenanceAction(AsmLiteWindowAction action)
        {
            return AsmLiteWindowActionModel.IsMaintenanceAction(action);
        }

        private ASMLiteInstallationState GetOrRefreshToolState(ASMLiteComponent component)
        {
            if (_cachedToolState.HasValue)
                return _cachedToolState.Value;

            var toolState = GetAsmLiteToolState(_selectedAvatar, component);
            _cachedToolState = toolState;
            return toolState;
        }

        private void InvalidateCachedEditorState(bool resetDiscoveredParamCount = false)
        {
            _cachedComponent = null;
            _lastRefreshFrame = -1;
            _cachedToolState = null;
            _cachedDisplayBudget = null;
            _cachedParamList = null;
            _cachedParamTree = null;
            _cachedInstallPathTree = null;

            if (resetDiscoveredParamCount)
                _discoveredParamCount = -1;
        }

        internal static ASMLiteInstallationState GetAsmLiteToolState(VRCAvatarDescriptor avatar, ASMLiteComponent component)
        {
            return ASMLiteWindowOperations.GetAsmLiteToolState(avatar, component);
        }

        private ASMLiteComponent GetOrRefreshComponent()
        {
            if (!_selectedAvatar)
            {
                InvalidateCachedEditorState();
                return null;
            }

            // Refresh once per editor frame. Multiple Draw* calls in the same OnGUI
            // invocation reuse the cached result: avoids 3× GetComponentInChildren
            // per repaint and ensures consistent state within a single frame.
            int frame = Time.frameCount;
            if (frame != _lastRefreshFrame)
            {
                _cachedComponent   = _selectedAvatar.GetComponentInChildren<ASMLiteComponent>(includeInactive: true);
                _lastRefreshFrame  = frame;
            }

            return _cachedComponent;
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

        private static string[] EnsureSizedStringArray(string[] source, int size)
        {
            if (size <= 0)
                return Array.Empty<string>();

            if (source != null && source.Length == size)
                return source;

            var resized = new string[size];
            if (source != null)
                Array.Copy(source, resized, Mathf.Min(source.Length, size));

            for (int i = 0; i < resized.Length; i++)
                resized[i] ??= string.Empty;

            return resized;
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

        private static int ResolveSnapshotSlotCount(string[] presetNamesBySlot)
        {
            return presetNamesBySlot == null || presetNamesBySlot.Length == 0 ? 0 : presetNamesBySlot.Length;
        }

        private static string NormalizeOptionalString(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();
        }

        private static string NormalizeInstallPath(string value)
        {
            return NormalizeSlashPath(value);
        }

        private static bool TryRefreshLiveInstallPathPrefix(ASMLiteComponent component, string contextLabel)
        {
            return ASMLiteWindowOperations.TryRefreshLiveInstallPathPrefix(component, contextLabel);
        }


        private static bool TryRetargetLiveFullControllerGeneratedAssets(ASMLiteComponent component, string generatedDir)
        {
            return ASMLiteWindowOperations.TryRetargetLiveFullControllerGeneratedAssets(component, generatedDir);
        }

        internal static bool TryReturnAttachedVendorizedToPackageManaged(ASMLiteComponent component, VRCAvatarDescriptor avatar)
        {
            return ASMLiteWindowOperations.TryReturnAttachedVendorizedToPackageManaged(component, avatar);
        }

        private void VendorizeAsmLite(ASMLiteComponent component, bool requireConfirmation = true, bool showDialogs = true)
        {
            if (component == null)
                return;

            const string modeLabel = "Vendorize ASM-Lite (Keep Attached)";
            if (requireConfirmation && showDialogs)
            {
                bool confirm = EditorUtility.DisplayDialog(
                    modeLabel,
                    "This will keep ASM-Lite attached and editable, mirror generated payload files into Assets/ASM-Lite/<AvatarName>/GeneratedAssets, and switch this avatar to those mirrored files. Continue?",
                    "Continue",
                    "Cancel");
                if (!confirm)
                    return;
            }

            var avatar = component.GetComponentInParent<VRCAvatarDescriptor>();
            if (avatar == null)
            {
                if (showDialogs)
                    EditorUtility.DisplayDialog(modeLabel, "No VRCAvatarDescriptor found for this ASM-Lite component.", "OK");
                return;
            }

            var result = ASMLiteWindowOperations.ExecuteAttachedVendorize(component, avatar);
            if (!result.Success)
            {
                Debug.LogError(result.ToLogString());
                if (showDialogs)
                    EditorUtility.DisplayDialog(modeLabel, result.Message, "OK");
                return;
            }

            if (result.DiscoveredParamCount >= 0)
                _discoveredParamCount = result.DiscoveredParamCount;

            InvalidateCachedEditorState();

            string vendorizedDir = result.MirrorResult?.TargetPath ?? component.vendorizedGeneratedAssetsPath;
            Debug.Log(result.Message);
            if (showDialogs)
                EditorUtility.DisplayDialog(modeLabel + " Complete", $"Vendorized assets folder:\n{vendorizedDir}\n\nASM-Lite remains attached and editable on this avatar.", "OK");
            Repaint();
        }

        private bool DetachAsmLite(ASMLiteComponent component, bool vendorizeToAssets, bool requireConfirmation = true, bool showDialogs = true)
        {
            if (component == null)
                return false;

            string modeLabel = vendorizeToAssets ? "Vendorize + Detach" : "Detach ASM-Lite";
            if (requireConfirmation && showDialogs)
            {
                bool confirm = EditorUtility.DisplayDialog(
                    modeLabel,
                    vendorizeToAssets
                        ? "This will copy generated assets into Assets, verify the references, bake ASM-Lite directly into your avatar, then remove the editable installation. Continue?"
                        : "This will bake ASM-Lite directly into your avatar, then remove the editable installation after verification. Continue?",
                    "Continue",
                    "Cancel");

                if (!confirm)
                    return false;
            }

            if (!ASMLiteWindowOperations.TryDetachInstallation(component, vendorizeToAssets, out var customization, out string detail))
            {
                Debug.LogError(detail);
                if (showDialogs)
                    EditorUtility.DisplayDialog(modeLabel, detail, "OK");
                return false;
            }

            _customizationDraft.ApplySnapshot(customization);
            InvalidateCachedEditorState(resetDiscoveredParamCount: true);

            string vendorizedDir = vendorizeToAssets ? NormalizeOptionalString(customization.VendorizedGeneratedAssetsPath) : string.Empty;
            string completion = detail;
            if (!string.IsNullOrWhiteSpace(vendorizedDir))
            {
                completion += $"\n\nVendorized assets folder:\n{vendorizedDir}";
                Debug.Log($"{detail} Vendorized generated assets to '{vendorizedDir}'.");
            }
            else
            {
                Debug.Log(detail);
            }

            if (showDialogs)
                EditorUtility.DisplayDialog(modeLabel + " Complete", completion, "OK");
            Repaint();
            return true;
        }

        private void ReturnToPackageManaged(bool showDialogs = true)
        {
            if (_selectedAvatar == null)
                return;

            var existing = GetOrRefreshComponent();
            if (existing != null)
            {
                if (!existing.useVendorizedGeneratedAssets)
                {
                    if (showDialogs)
                    {
                        EditorUtility.DisplayDialog(
                            "Already Package Managed",
                            "This avatar already has an ASM-Lite component attached and editable.",
                            "OK");
                    }
                    return;
                }

                Undo.RecordObject(existing, "Disable ASM-Lite Vendorized Assets");
                if (!TryReturnAttachedVendorizedToPackageManaged(existing, _selectedAvatar))
                {
                    if (showDialogs)
                    {
                        EditorUtility.DisplayDialog(
                            "Return to Package Managed",
                            "Failed to restore package-managed ASM-Lite references or clean vendorized generated assets on the attached avatar.",
                            "OK");
                    }
                    return;
                }

                InvalidateCachedEditorState(resetDiscoveredParamCount: true);

                if (showDialogs)
                {
                    EditorUtility.DisplayDialog(
                        "Package Managed Restored",
                        "ASM-Lite remains attached and editable. This avatar now uses package-managed generated payload references again.",
                        "OK");
                }
                Repaint();
                return;
            }

            var pendingSnapshot = CapturePendingCustomizationSnapshot();
            var result = ASMLiteWindowOperations.ExecuteDetachedReturnToPackageManagedRecovery(_selectedAvatar, pendingSnapshot);
            if (!result.Success)
            {
                Debug.LogError(result.ToLogString());
                if (showDialogs)
                {
                    EditorUtility.DisplayDialog(
                        "Return to Package Managed",
                        result.Message,
                        "OK");
                }
                return;
            }

            if (result.DiscoveredParamCount >= 0)
                _discoveredParamCount = result.DiscoveredParamCount;

            InvalidateCachedEditorState(resetDiscoveredParamCount: false);
            var recoveredComponent = GetOrRefreshComponent();
            if (recoveredComponent != null)
                CopyComponentCustomizationToPending(recoveredComponent);

            Debug.Log(result.ToLogString());
            if (showDialogs)
            {
                EditorUtility.DisplayDialog(
                    "Package Managed Restored",
                    "ASM-Lite has been re-attached in package-managed mode for this avatar.\n\nYou can now edit settings and rebuild normally.",
                    "OK");
            }
            Repaint();
        }

        private ASMLiteMigrationContinuityService.ComponentCustomizationSnapshot CapturePendingCustomizationSnapshot()
        {
            return _customizationDraft.ToComponentSnapshot();
        }

        private void CopyPendingCustomizationToComponent(ASMLiteComponent component)
        {
            if (component == null)
                return;

            _customizationDraft.ApplyToComponent(component, "Apply ASM-Lite Pending Customization");
        }

        private void CopyComponentCustomizationToPending(ASMLiteComponent component)
        {
            if (component == null)
                return;

            _customizationDraft.RefreshFromComponent(component);
        }

        private static bool TryAdoptInstallPathFromMoveMenu(
            ASMLiteComponent component,
            VRCAvatarDescriptor avatar,
            out string adoptedInstallPrefix,
            out int removedMoveComponents)
        {
            var adoption = ASMLiteMigrationContinuityService.TryAdoptInstallPathFromMoveMenu(component, avatar);
            adoptedInstallPrefix = adoption.AdoptedInstallPrefix;
            removedMoveComponents = adoption.RemovedMoveComponents;
            return adoption.HasChanges;
        }

        private void AddPrefabToAvatar(bool showDialogs = true)
        {
            if (_selectedAvatar == null)
                return;
            if (!CheckGenerationBudget(null, showDialogs)) return;

            var existing = _selectedAvatar.GetComponentInChildren<ASMLiteComponent>(includeInactive: true);
            if (existing != null)
            {
                if (!showDialogs)
                {
                    Debug.LogWarning($"[ASM-Lite] Add Prefab: no-dialog mode skipped duplicate add because an ASM-Lite component is already attached to '{_selectedAvatar.gameObject.name}'.");
                    return;
                }

                bool replace = EditorUtility.DisplayDialog(
                    "ASM-Lite Already Present",
                    "An ASM-Lite component is already on this avatar.\n\n" +
                    "Do you want to add another instance?",
                    "Add Anyway", "Cancel");
                if (!replace)
                    return;
            }

            ASMLiteWindowOperations.CreatePrefab();

            var prefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ASMLiteAssetPaths.Prefab);

            if (prefabAsset == null)
            {
                Debug.LogError($"[ASM-Lite] Could not load prefab at {ASMLiteAssetPaths.Prefab}.");
                if (showDialogs)
                {
                    EditorUtility.DisplayDialog(
                        "ASM-Lite: Error",
                        $"Could not load prefab at {ASMLiteAssetPaths.Prefab}.\nCheck the Console for details.",
                        "OK");
                }
                return;
            }

            Undo.SetCurrentGroupName("Add ASM-Lite Prefab");
            int group = Undo.GetCurrentGroup();

            var instance = ASMLitePrefabCreator.InstantiateForAvatar(prefabAsset, _selectedAvatar, _selectedAvatar.transform);
            var component = instance != null ? instance.GetComponent<ASMLiteComponent>() : null;
            if (component == null)
            {
                if (instance != null)
                    Undo.DestroyObjectImmediate(instance);
                Debug.LogError("[ASM-Lite] Add Prefab failed: the template did not instantiate an ASM-Lite component.");
                return;
            }

            CopyPendingCustomizationToComponent(component);
            if (!ASMLiteWindowOperations.TryRefreshLiveFullControllerWiring(instance, component, "Add Prefab"))
            {
                Debug.LogError("[ASM-Lite] Failed to refresh live FullController wiring on newly added prefab instance.");
                Undo.DestroyObjectImmediate(instance);
                return;
            }

            Undo.RegisterCreatedObjectUndo(instance, "Add ASM-Lite Prefab");
            Undo.CollapseUndoOperations(group);

            InvalidateCachedEditorState();
            Selection.activeGameObject = instance;
            EditorGUIUtility.PingObject(instance);

            Debug.Log($"[ASM-Lite] Prefab added to '{_selectedAvatar.gameObject.name}' with {_pendingSlotCount} slot(s). Baking assets...");

            // Immediately bake so assets are populated before the user hits Play.
            // Invalidate and re-fetch through the cache so the component reference
            // is consistent with subsequent GetOrRefreshComponent() calls.
            InvalidateCachedEditorState();
            component = GetOrRefreshComponent();
            if (component != null)
                BakeAssets(component, showDialogs, stagePackageManagedGeneratedAssets: false);

            Repaint();
        }

        private void BakeAssets(ASMLiteComponent component, bool showDialogs = true, bool stagePackageManagedGeneratedAssets = true)
        {
            if (component == null)
                return;
            if (!CheckGenerationBudget(component, showDialogs)) return;

            try
            {
                var result = ASMLiteWindowOperations.ExecuteRebuild(component, _selectedAvatar, stagePackageManagedGeneratedAssets);
                if (result.DiscoveredParamCount >= 0)
                    _discoveredParamCount = result.DiscoveredParamCount;
                if (result.Exception != null)
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(result.Exception).Throw();
                if (!result.Completed)
                    return;

                if (ASMLitePrefabCreator.ProcessLegacyRegistrations(component.gameObject, remove: true))
                {
                    Undo.RecordObject(component, "Rebuild ASM-Lite (migration)");
                    ASMLiteMigrationContinuityService.ApplyCustomizationSnapshot(component,
                        ASMLiteMigrationContinuityService.CaptureCustomizationSnapshot(component));
                    EditorUtility.SetDirty(component);
                    InvalidateCachedEditorState();
                }

                var migrationOutcome = ASMLiteMigrationContinuityService.CreateOutcomeReport(
                    ASMLiteBuilder.GetLatestLegacyAliasContinuityReport(),
                    result.MigrationReport,
                    default);
                string migrationSummary = migrationOutcome.ToCompactSummary();
                if (migrationOutcome.HasNonCriticalSignals)
                    Debug.LogWarning($"[ASM-Lite] Migration outcome: {migrationSummary}");
                else
                    Debug.Log($"[ASM-Lite] Assets baked for '{component.gameObject.name}' via generated assets + VRCFury FullController wiring. {migrationSummary}");
            }
            catch (System.Exception ex)
            {
                if (showDialogs)
                {
                    EditorUtility.DisplayDialog(
                        "ASM-Lite: Build Error",
                        $"An error occurred while baking assets:\n\n{ex.Message}\n\nCheck the Console for details.",
                        "OK");
                }
                Debug.LogException(ex);
            }
        }

        private void RemovePrefab(ASMLiteComponent component)
        {
            if (!ASMLiteWindowOperations.TryRemoveInstallation(component, out string detail))
            {
                Debug.LogError(detail);
                return;
            }

            InvalidateCachedEditorState(resetDiscoveredParamCount: true);
            Debug.Log(detail);
            Repaint();
        }

        // ── Lifecycle ─────────────────────────────────────────────────────────

        /// <summary>
        /// Reads the slot count and icon settings from the existing ASMLiteComponent on
        /// <see cref="_selectedAvatar"/> and stores them in the pending fields.
        /// Routes through the per-frame cache rather than calling GetComponentInChildren directly.
        /// </summary>
        private void SyncPendingSlotCountFromAvatar()
        {
            var existing = GetOrRefreshComponent();
            if (existing != null)
            {
                var adoption = ASMLiteMigrationContinuityService.TryAdoptInstallPathFromMoveMenu(existing, _selectedAvatar);
                if (adoption.HasChanges)
                {
                    var adoptionReport = ASMLiteMigrationContinuityService.CreateOutcomeReport(
                        default,
                        default,
                        adoption);
                    Debug.Log($"[ASM-Lite] Migration outcome: {adoptionReport.ToCompactSummary()}");
                }

                CopyComponentCustomizationToPending(existing);
                return;
            }

            _pendingUseVendorizedGeneratedAssets = false;
            _pendingVendorizedGeneratedAssetsPath = string.Empty;
        }

        private void OnSelectionChange()
        {
            if (Selection.activeGameObject == null)
                return;

            var descriptor = Selection.activeGameObject
                .GetComponentInParent<VRCAvatarDescriptor>(includeInactive: true)
                ?? Selection.activeGameObject.GetComponent<VRCAvatarDescriptor>();

            if (descriptor != null && descriptor != _selectedAvatar)
            {
                _selectedAvatar  = descriptor;
                InvalidateCachedEditorState(resetDiscoveredParamCount: true);
                SyncPendingSlotCountFromAvatar();

                Repaint();
            }
        }

        internal void QueueVisibleAutomationAction(AsmLiteWindowAction action)
        {
            _queuedVisibleAutomationAction = action;
            _queuedVisibleAutomationAvatar = _selectedAvatar;
            ScheduleQueuedVisibleAutomationAction();
            Repaint();
        }

        internal void ConfigureExternalVisibleAutomationOverlay(string statePath, string ackPath)
            => SmokePresentationCallbacks.ConfigureExternalOverlay(statePath, ackPath);

        internal void SetVisibleAutomationOverlayStatus(
            string title,
            string step,
            int stepIndex = 0,
            int totalSteps = 0,
            VisibleAutomationOverlayState state = VisibleAutomationOverlayState.Running,
            bool presentationMode = false,
            string[] checklistItems = null)
            => SmokePresentationCallbacks.SetOverlayStatus(title, step, stepIndex, totalSteps, state, presentationMode, checklistItems);

        internal void ClearVisibleAutomationOverlay()
            => _smokePresentationCallbacks?.ClearOverlay();

        internal enum VisibleAutomationOverlayHostKind
        {
            DetachedAuxiliaryWindows,
            ExternalPythonProcess,
        }

        internal readonly struct VisibleAutomationOverlayHostSnapshot
        {
            internal VisibleAutomationOverlayHostSnapshot(
                VisibleAutomationOverlayHostKind hostKind,
                Rect screenBounds,
                bool hasStatusWindow,
                Rect statusWindowRect,
                bool hasChecklistWindow,
                Rect checklistWindowRect,
                bool hasCompletionReviewWindow,
                Rect completionReviewWindowRect,
                bool usingHostWindowFallbackBounds,
                string externalOverlayStatePath,
                string externalOverlayAckPath,
                bool externalOverlayStateFileExists)
            {
                HostKind = hostKind;
                ScreenBounds = screenBounds;
                HasStatusWindow = hasStatusWindow;
                StatusWindowRect = statusWindowRect;
                HasChecklistWindow = hasChecklistWindow;
                ChecklistWindowRect = checklistWindowRect;
                HasCompletionReviewWindow = hasCompletionReviewWindow;
                CompletionReviewWindowRect = completionReviewWindowRect;
                UsingHostWindowFallbackBounds = usingHostWindowFallbackBounds;
                ExternalOverlayStatePath = externalOverlayStatePath ?? string.Empty;
                ExternalOverlayAckPath = externalOverlayAckPath ?? string.Empty;
                ExternalOverlayStateFileExists = externalOverlayStateFileExists;
            }

            public VisibleAutomationOverlayHostKind HostKind { get; }
            public Rect ScreenBounds { get; }
            public bool HasStatusWindow { get; }
            public Rect StatusWindowRect { get; }
            public bool HasChecklistWindow { get; }
            public Rect ChecklistWindowRect { get; }
            public bool HasCompletionReviewWindow { get; }
            public Rect CompletionReviewWindowRect { get; }
            public bool UsingHostWindowFallbackBounds { get; }
            public string ExternalOverlayStatePath { get; }
            public string ExternalOverlayAckPath { get; }
            public bool ExternalOverlayStateFileExists { get; }
        }

        [Serializable]
        internal sealed class VisibleAutomationExternalOverlayChecklistItem
        {
            public string text = string.Empty;
            public string state = string.Empty;
        }

        [Serializable]
        internal sealed class VisibleAutomationExternalOverlayStateDocument
        {
            public string sessionId = string.Empty;
            public bool sessionActive;
            public bool presentationMode;
            public string title = string.Empty;
            public string step = string.Empty;
            public int stepIndex;
            public int totalSteps;
            public string state = string.Empty;
            public VisibleAutomationExternalOverlayChecklistItem[] checklist = Array.Empty<VisibleAutomationExternalOverlayChecklistItem>();
            public bool completionReviewVisible;
            public int completionReviewRequestId;
            public string completionReviewTitle = string.Empty;
            public string completionReviewMessage = string.Empty;
            public bool completionReviewAcknowledged;
            public long updatedUtcTicks;
        }

        [Serializable]
        internal sealed class VisibleAutomationExternalOverlayAckDocument
        {
            public string sessionId = string.Empty;
            public int completionReviewRequestId;
            public bool acknowledged;
            public long acknowledgedUtcTicks;
        }

        internal enum VisibleAutomationOverlayState
        {
            Running,
            Success,
            Failure,
            Warning,
        }

        internal enum VisibleAutomationChecklistItemState
        {
            Pending,
            Active,
            Completed,
            Failed,
            Warning,
        }

        // ── Nested types ──────────────────────────────────────────────────────

        private class MenuTreeNode
        {
            public string Name;
            public string FullPath;
            public readonly List<MenuTreeNode> Children = new List<MenuTreeNode>();
        }

        /// <summary>
        /// Node in the parameter-backup tree. Leaf nodes (IsParam == true) represent
        /// individual parameters with a checkbox. Interior nodes are menu folders.
        /// </summary>
        private class ParamTreeNode
        {
            public string Name;
            public string MenuPath;   // non-null / set for folder nodes
            public string ParamName;  // non-null for leaf param nodes
            public bool IsParam => ParamName != null;
            public readonly List<ParamTreeNode> Children = new List<ParamTreeNode>();
        }
    }
}
