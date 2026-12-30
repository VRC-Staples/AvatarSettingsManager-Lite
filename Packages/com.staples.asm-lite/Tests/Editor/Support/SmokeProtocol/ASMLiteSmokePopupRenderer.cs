using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using static ASMLite.Editor.ASMLiteWindow;

namespace ASMLite.Tests.Editor
{
    internal sealed class ASMLiteSmokePopupRenderer
    {
        // Borrowed for a single synchronous render; the renderer never retains checklist state.
        internal struct Frame
        {
            internal string Title;
            internal string Step;
            internal int StepIndex;
            internal int TotalSteps;
            internal VisibleAutomationOverlayState State;
            internal bool PresentationMode;
            internal string[] ChecklistItems;
            internal VisibleAutomationChecklistItemState[] ChecklistStates;
            internal double[] ChecklistStateChangedAt;
            internal int CompletedChecklistItems;
            internal bool ReviewVisible;
            internal string ReviewTitle;
            internal string ReviewMessage;
        }

        private const float VisibleAutomationChecklistCompactItemHeight = 40f;

        private readonly ASMLiteSmokeDisplayLayout _layout;
        private readonly Action _acknowledgeReview;
        private VisibleAutomationStatusOverlayWindow _status;
        private VisibleAutomationChecklistOverlayWindow _checklist;
        private VisibleAutomationCompletionReviewOverlayWindow _review;

        internal ASMLiteSmokePopupRenderer(ASMLiteSmokeDisplayLayout layout, Action acknowledgeReview)
        {
            _layout = layout;
            _acknowledgeReview = acknowledgeReview;
        }

        internal static bool IsSupported => !Application.isBatchMode
            && SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;

        internal bool NeedsResync(bool hasStatus, bool hasChecklist, bool hasReview)
        {
            return (hasStatus && _status == null)
                || (hasChecklist && _checklist == null)
                || (hasReview && _review == null);
        }

        internal void Render(in Frame frame, bool hasStatus, bool hasChecklist)
        {
            if (hasStatus || hasChecklist)
                RenderStatusAndChecklist(frame, hasStatus, hasChecklist);
            else
                Close(ref _status);

            if (!frame.ReviewVisible || !_layout.TryGetReviewRect(out Rect rect))
            {
                CloseReview();
                return;
            }

            if (_review == null)
            {
                _review = ScriptableObject.CreateInstance<VisibleAutomationCompletionReviewOverlayWindow>();
                _review.Acknowledge = _acknowledgeReview;
            }

            _review.Sync(frame, rect);
        }

        private void RenderStatusAndChecklist(in Frame frame, bool hasStatus, bool hasChecklist)
        {
            if (!_layout.TryGetOverlayRects(frame.PresentationMode, out Rect statusRect, out Rect checklistRect))
            {
                CloseAll();
                return;
            }

            if (hasStatus)
            {
                if (_status == null)
                    _status = ScriptableObject.CreateInstance<VisibleAutomationStatusOverlayWindow>();

                _status.Sync(frame, statusRect);
            }
            else
            {
                Close(ref _status);
            }

            if (hasChecklist)
            {
                if (_checklist == null)
                    _checklist = ScriptableObject.CreateInstance<VisibleAutomationChecklistOverlayWindow>();

                _checklist.Sync(frame, checklistRect);
            }
            else
            {
                Close(ref _checklist);
            }
        }

        internal (Rect? Status, Rect? Checklist, Rect? Review) GetWindowRects()
        {
            return (_status != null ? _status.position : (Rect?)null,
                _checklist != null ? _checklist.position : (Rect?)null,
                _review != null ? _review.position : (Rect?)null);
        }

        internal void CloseAll()
        {
            Close(ref _status);
            Close(ref _checklist);
            CloseReview();
        }

        internal void CloseReview()
        {
            Close(ref _review);
        }

        internal void RepaintReview()
        {
            if (_review != null)
                _review.Repaint();
        }

        private static void Close<T>(ref T window) where T : EditorWindow
        {
            if (window == null)
                return;

            window.Close();
            window = null;
        }

        private static string BuildMetaText(in Frame frame)
        {
            string progress = ASMLiteSmokePresentationText.Progress(frame.StepIndex, frame.TotalSteps);
            if (!frame.PresentationMode)
                return progress;

            return string.IsNullOrEmpty(progress) ? "Presentation Mode" : progress + " • Presentation Mode";
        }

        private sealed class VisibleAutomationChecklistVisualRefs
        {
            public VisualElement Root;
            public VisualElement Accent;
            public Label Glyph;
            public Label Text;
            public VisualElement Badge;
            public Label BadgeLabel;
            public Label StepLabel;
        }

        private static string GetVisibleAutomationChecklistItemGlyph(VisibleAutomationChecklistItemState state)
        {
            switch (state)
            {
                case VisibleAutomationChecklistItemState.Completed:
                    return "✓";
                case VisibleAutomationChecklistItemState.Failed:
                    return "!";
                case VisibleAutomationChecklistItemState.Warning:
                    return "!";
                case VisibleAutomationChecklistItemState.Active:
                    return "•";
                default:
                    return "○";
            }
        }

        private static string GetVisibleAutomationChecklistItemStatusLabel(VisibleAutomationChecklistItemState state)
        {
            switch (state)
            {
                case VisibleAutomationChecklistItemState.Completed:
                    return "DONE";
                case VisibleAutomationChecklistItemState.Failed:
                    return "FAIL";
                case VisibleAutomationChecklistItemState.Warning:
                    return "WARN";
                case VisibleAutomationChecklistItemState.Active:
                    return "LIVE";
                default:
                    return "WAIT";
            }
        }

        internal static void GetVisibleAutomationChecklistItemPalette(
            VisibleAutomationChecklistItemState state,
            double stateAgeSeconds,
            double now,
            bool presentationMode,
            out Color backgroundColor,
            out Color borderColor,
            out Color accentColor,
            out Color textColor,
            out Color badgeColor,
            out Color badgeTextColor,
            out Color glyphColor)
        {
            switch (state)
            {
                case VisibleAutomationChecklistItemState.Completed:
                    {
                        if (presentationMode)
                        {
                            backgroundColor = new Color(0.12f, 0.26f, 0.18f, 0.97f);
                            borderColor = new Color(0.28f, 0.64f, 0.44f, 0.98f);
                            accentColor = new Color(0.34f, 0.82f, 0.56f, 1f);
                            textColor = Color.white;
                            badgeColor = new Color(0.24f, 0.58f, 0.40f, 1f);
                            badgeTextColor = Color.white;
                            glyphColor = new Color(0.84f, 1f, 0.90f, 1f);
                            break;
                        }

                        float flash = Mathf.Clamp01(1f - (float)(stateAgeSeconds / 0.9d));
                        backgroundColor = Color.Lerp(
                            new Color(0.08f, 0.15f, 0.11f, 0.94f),
                            new Color(0.18f, 0.34f, 0.24f, 0.98f),
                            flash);
                        borderColor = Color.Lerp(
                            new Color(0.20f, 0.48f, 0.32f, 0.95f),
                            new Color(0.34f, 0.78f, 0.54f, 1f),
                            flash);
                        accentColor = Color.Lerp(
                            new Color(0.22f, 0.62f, 0.40f, 1f),
                            new Color(0.40f, 0.95f, 0.63f, 1f),
                            flash);
                        textColor = Color.white;
                        badgeColor = Color.Lerp(
                            new Color(0.18f, 0.44f, 0.30f, 1f),
                            new Color(0.28f, 0.70f, 0.46f, 1f),
                            flash);
                        badgeTextColor = Color.white;
                        glyphColor = new Color(0.84f, 1f, 0.90f, 1f);
                        break;
                    }
                case VisibleAutomationChecklistItemState.Failed:
                    backgroundColor = new Color(0.15f, 0.08f, 0.09f, 0.98f);
                    borderColor = new Color(0.66f, 0.24f, 0.24f, 0.96f);
                    accentColor = new Color(0.88f, 0.32f, 0.32f, 1f);
                    textColor = Color.white;
                    badgeColor = new Color(0.58f, 0.20f, 0.20f, 1f);
                    badgeTextColor = Color.white;
                    glyphColor = new Color(1f, 0.88f, 0.88f, 1f);
                    break;
                case VisibleAutomationChecklistItemState.Warning:
                    backgroundColor = new Color(0.15f, 0.12f, 0.07f, 0.98f);
                    borderColor = new Color(0.72f, 0.54f, 0.16f, 0.96f);
                    accentColor = new Color(0.94f, 0.72f, 0.20f, 1f);
                    textColor = Color.white;
                    badgeColor = new Color(0.66f, 0.50f, 0.14f, 1f);
                    badgeTextColor = new Color(0.16f, 0.11f, 0.03f, 1f);
                    glyphColor = new Color(1f, 0.95f, 0.78f, 1f);
                    break;
                case VisibleAutomationChecklistItemState.Active:
                    {
                        if (presentationMode)
                        {
                            backgroundColor = new Color(0.11f, 0.17f, 0.24f, 0.98f);
                            borderColor = new Color(0.28f, 0.56f, 0.82f, 0.99f);
                            accentColor = new Color(0.30f, 0.70f, 0.96f, 1f);
                            textColor = Color.white;
                            badgeColor = new Color(0.22f, 0.50f, 0.76f, 1f);
                            badgeTextColor = Color.white;
                            glyphColor = new Color(0.86f, 0.95f, 1f, 1f);
                            break;
                        }

                        float pulse = 0.5f + 0.5f * Mathf.Sin((float)(now * 4.5d));
                        backgroundColor = Color.Lerp(
                            new Color(0.08f, 0.11f, 0.16f, 0.95f),
                            new Color(0.12f, 0.20f, 0.28f, 0.99f),
                            pulse);
                        borderColor = Color.Lerp(
                            new Color(0.20f, 0.40f, 0.58f, 0.96f),
                            new Color(0.32f, 0.68f, 0.94f, 1f),
                            pulse);
                        accentColor = Color.Lerp(
                            new Color(0.20f, 0.48f, 0.76f, 1f),
                            new Color(0.34f, 0.78f, 1f, 1f),
                            pulse);
                        textColor = Color.white;
                        badgeColor = Color.Lerp(
                            new Color(0.16f, 0.40f, 0.62f, 1f),
                            new Color(0.26f, 0.62f, 0.90f, 1f),
                            pulse);
                        badgeTextColor = Color.white;
                        glyphColor = new Color(0.86f, 0.95f, 1f, 1f);
                        break;
                    }
                default:
                    backgroundColor = new Color(0.08f, 0.10f, 0.13f, 0.92f);
                    borderColor = new Color(0.19f, 0.25f, 0.31f, 0.90f);
                    accentColor = new Color(0.25f, 0.31f, 0.37f, 0.92f);
                    textColor = new Color(0.84f, 0.88f, 0.93f, 0.95f);
                    badgeColor = new Color(0.16f, 0.19f, 0.23f, 1f);
                    badgeTextColor = new Color(0.77f, 0.82f, 0.88f, 0.95f);
                    glyphColor = new Color(0.74f, 0.79f, 0.85f, 0.95f);
                    break;
            }
        }

        private static void GetVisibleAutomationOverlayPalette(
            VisibleAutomationOverlayState state,
            out Color accentColor,
            out Color backgroundColor,
            out Color borderColor,
            out Color badgeColor,
            out Color badgeTextColor)
        {
            switch (state)
            {
                case VisibleAutomationOverlayState.Success:
                    accentColor = new Color(0.22f, 0.75f, 0.45f, 1f);
                    backgroundColor = new Color(0.06f, 0.11f, 0.08f, 0.96f);
                    borderColor = new Color(0.24f, 0.60f, 0.39f, 0.95f);
                    badgeColor = new Color(0.18f, 0.46f, 0.30f, 1f);
                    badgeTextColor = Color.white;
                    break;
                case VisibleAutomationOverlayState.Failure:
                    accentColor = new Color(0.86f, 0.30f, 0.30f, 1f);
                    backgroundColor = new Color(0.13f, 0.07f, 0.08f, 0.97f);
                    borderColor = new Color(0.58f, 0.22f, 0.22f, 0.96f);
                    badgeColor = new Color(0.52f, 0.18f, 0.18f, 1f);
                    badgeTextColor = Color.white;
                    break;
                case VisibleAutomationOverlayState.Warning:
                    accentColor = new Color(0.90f, 0.67f, 0.22f, 1f);
                    backgroundColor = new Color(0.13f, 0.10f, 0.06f, 0.97f);
                    borderColor = new Color(0.62f, 0.47f, 0.17f, 0.95f);
                    badgeColor = new Color(0.60f, 0.45f, 0.14f, 1f);
                    badgeTextColor = new Color(0.12f, 0.08f, 0.02f, 1f);
                    break;
                default:
                    accentColor = new Color(0.18f, 0.65f, 0.70f, 1f);
                    backgroundColor = new Color(0.07f, 0.08f, 0.10f, 0.94f);
                    borderColor = new Color(0.14f, 0.39f, 0.43f, 0.96f);
                    badgeColor = new Color(0.15f, 0.39f, 0.43f, 1f);
                    badgeTextColor = Color.white;
                    break;
            }
        }

        private abstract class VisibleAutomationOverlayPopupWindowBase : EditorWindow
        {
            private const float PositionSyncEpsilon = 0.5f;

            private bool _hasBeenShown;

            protected static void ApplyBorder(VisualElement element, Color color, float width = 1f)
            {
                if (element == null)
                    return;

                element.style.borderLeftWidth = width;
                element.style.borderRightWidth = width;
                element.style.borderTopWidth = width;
                element.style.borderBottomWidth = width;
                element.style.borderLeftColor = color;
                element.style.borderRightColor = color;
                element.style.borderTopColor = color;
                element.style.borderBottomColor = color;
            }

            protected void ShowOverlayWindow(Rect rect)
            {
                titleContent = GUIContent.none;
                minSize = new Vector2(120f, 60f);
                maxSize = new Vector2(10000f, 10000f);

                if (!_hasBeenShown)
                {
                    position = rect;
                    ShowAuxWindow();
                    position = rect;
                    _hasBeenShown = true;
                    return;
                }

                if (!HasMeaningfulPositionChange(position, rect))
                    return;

                position = rect;
                Repaint();
            }

            private static bool HasMeaningfulPositionChange(Rect current, Rect next)
            {
                return Mathf.Abs(current.x - next.x) > PositionSyncEpsilon
                    || Mathf.Abs(current.y - next.y) > PositionSyncEpsilon
                    || Mathf.Abs(current.width - next.width) > PositionSyncEpsilon
                    || Mathf.Abs(current.height - next.height) > PositionSyncEpsilon;
            }

            protected virtual void OnDisable()
            {
                _hasBeenShown = false;
            }
        }

        private sealed class VisibleAutomationStatusOverlayWindow : VisibleAutomationOverlayPopupWindowBase
        {
            private VisualElement _panel;
            private VisualElement _accent;
            private Label _titleLabel;
            private Label _metaLabel;
            private Label _stepLabel;
            private VisualElement _badge;
            private Label _badgeLabel;

            public void CreateGUI()
            {
                rootVisualElement.style.backgroundColor = new Color(0f, 0f, 0f, 0f);
                rootVisualElement.style.paddingLeft = 0f;
                rootVisualElement.style.paddingRight = 0f;
                rootVisualElement.style.paddingTop = 0f;
                rootVisualElement.style.paddingBottom = 0f;
                rootVisualElement.pickingMode = PickingMode.Ignore;

                _panel = new VisualElement { pickingMode = PickingMode.Ignore };
                _panel.style.flexDirection = FlexDirection.Column;
                _panel.style.flexGrow = 1f;
                _panel.style.overflow = Overflow.Hidden;
                rootVisualElement.Add(_panel);

                _accent = new VisualElement { pickingMode = PickingMode.Ignore };
                _accent.style.height = 4f;
                _panel.Add(_accent);

                var body = new VisualElement { pickingMode = PickingMode.Ignore };
                body.style.flexDirection = FlexDirection.Column;
                body.style.flexGrow = 1f;
                body.style.paddingLeft = 16f;
                body.style.paddingRight = 16f;
                body.style.paddingTop = 14f;
                body.style.paddingBottom = 14f;
                _panel.Add(body);

                var headerRow = new VisualElement { pickingMode = PickingMode.Ignore };
                headerRow.style.flexDirection = FlexDirection.Row;
                headerRow.style.alignItems = Align.FlexStart;
                body.Add(headerRow);

                var titleColumn = new VisualElement { pickingMode = PickingMode.Ignore };
                titleColumn.style.flexDirection = FlexDirection.Column;
                titleColumn.style.flexGrow = 1f;
                titleColumn.style.marginRight = 12f;
                headerRow.Add(titleColumn);

                _titleLabel = new Label { pickingMode = PickingMode.Ignore };
                _titleLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
                titleColumn.Add(_titleLabel);

                _metaLabel = new Label { pickingMode = PickingMode.Ignore };
                titleColumn.Add(_metaLabel);

                _badge = new VisualElement { pickingMode = PickingMode.Ignore };
                _badge.style.minWidth = 96f;
                _badge.style.height = 22f;
                _badge.style.justifyContent = Justify.Center;
                _badge.style.alignItems = Align.Center;
                _badge.style.paddingLeft = 10f;
                _badge.style.paddingRight = 10f;
                headerRow.Add(_badge);

                _badgeLabel = new Label { pickingMode = PickingMode.Ignore };
                _badgeLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
                _badge.Add(_badgeLabel);

                _stepLabel = new Label { pickingMode = PickingMode.Ignore };
                _stepLabel.style.whiteSpace = WhiteSpace.Normal;
                _stepLabel.style.marginTop = 12f;
                _stepLabel.style.flexGrow = 1f;
                body.Add(_stepLabel);
            }

            internal void Sync(in Frame frame, Rect rect)
            {
                ShowOverlayWindow(rect);
                if (_panel == null)
                    return;

                GetVisibleAutomationOverlayPalette(
                    frame.State,
                    out Color accentColor,
                    out Color backgroundColor,
                    out Color borderColor,
                    out Color badgeColor,
                    out Color badgeTextColor);

                bool presentationMode = frame.PresentationMode;
                _panel.style.backgroundColor = backgroundColor;
                ApplyBorder(_panel, borderColor);
                _accent.style.backgroundColor = accentColor;
                _titleLabel.text = string.IsNullOrWhiteSpace(frame.Title)
                    ? "ASM-Lite visible smoke test"
                    : frame.Title;
                _titleLabel.style.fontSize = presentationMode ? 15 : 12;
                _titleLabel.style.color = Color.white;

                string metaText = BuildMetaText(frame);
                _metaLabel.text = metaText;
                _metaLabel.style.display = string.IsNullOrEmpty(metaText) ? DisplayStyle.None : DisplayStyle.Flex;
                _metaLabel.style.fontSize = presentationMode ? 11 : 10;
                _metaLabel.style.color = new Color(0.74f, 0.82f, 0.91f, 0.96f);

                _stepLabel.text = frame.Step;
                _stepLabel.style.fontSize = presentationMode ? 16 : 12;
                _stepLabel.style.color = new Color(0.95f, 0.97f, 0.99f, 1f);

                _badge.style.backgroundColor = badgeColor;
                _badgeLabel.text = ASMLiteSmokePresentationText.Status(frame.State);
                _badgeLabel.style.fontSize = presentationMode ? 11 : 10;
                _badgeLabel.style.color = badgeTextColor;
            }
        }

        private sealed class VisibleAutomationChecklistOverlayWindow : VisibleAutomationOverlayPopupWindowBase
        {
            private VisualElement _panel;
            private VisualElement _accent;
            private Label _titleLabel;
            private Label _metaLabel;
            private ScrollView _scrollView;
            private VisualElement _itemsContainer;
            private readonly List<VisibleAutomationChecklistVisualRefs> _itemVisuals = new List<VisibleAutomationChecklistVisualRefs>();

            public void CreateGUI()
            {
                rootVisualElement.style.backgroundColor = new Color(0f, 0f, 0f, 0f);
                rootVisualElement.pickingMode = PickingMode.Ignore;

                _panel = new VisualElement { pickingMode = PickingMode.Ignore };
                _panel.style.flexDirection = FlexDirection.Column;
                _panel.style.flexGrow = 1f;
                _panel.style.overflow = Overflow.Hidden;
                rootVisualElement.Add(_panel);

                _accent = new VisualElement { pickingMode = PickingMode.Ignore };
                _accent.style.height = 5f;
                _panel.Add(_accent);

                var body = new VisualElement { pickingMode = PickingMode.Ignore };
                body.style.flexDirection = FlexDirection.Column;
                body.style.flexGrow = 1f;
                body.style.paddingLeft = 12f;
                body.style.paddingRight = 10f;
                body.style.paddingTop = 12f;
                body.style.paddingBottom = 12f;
                _panel.Add(body);

                _titleLabel = new Label("Visible Smoke Checklist") { pickingMode = PickingMode.Ignore };
                _titleLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
                body.Add(_titleLabel);

                _metaLabel = new Label { pickingMode = PickingMode.Ignore };
                _metaLabel.style.marginTop = 2f;
                body.Add(_metaLabel);

                _scrollView = new ScrollView(ScrollViewMode.Vertical)
                {
                    pickingMode = PickingMode.Ignore,
                };
                _scrollView.style.flexGrow = 1f;
                _scrollView.style.marginTop = 10f;
                _scrollView.style.paddingRight = 2f;
                _scrollView.verticalScrollerVisibility = ScrollerVisibility.AlwaysVisible;
                _scrollView.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
                body.Add(_scrollView);

                _itemsContainer = new VisualElement { pickingMode = PickingMode.Ignore };
                _itemsContainer.style.flexDirection = FlexDirection.Column;
                _itemsContainer.style.flexGrow = 1f;
                _scrollView.Add(_itemsContainer);
            }

            internal void Sync(in Frame frame, Rect rect)
            {
                ShowOverlayWindow(rect);
                if (_panel == null)
                    return;

                bool presentationMode = frame.PresentationMode;
                int totalItems = frame.ChecklistItems.Length;
                int completedItems = frame.CompletedChecklistItems;

                _panel.style.backgroundColor = new Color(0.05f, 0.07f, 0.09f, 0.96f);
                ApplyBorder(_panel, new Color(0.14f, 0.39f, 0.43f, 0.96f));
                _accent.style.backgroundColor = new Color(0.18f, 0.65f, 0.70f, 1f);

                _titleLabel.text = "Visible Smoke Checklist";
                _titleLabel.style.fontSize = presentationMode ? 13 : 11;
                _titleLabel.style.color = Color.white;

                _metaLabel.text = $"Completed {completedItems}/{totalItems} • Scroll for full test list";
                _metaLabel.style.fontSize = presentationMode ? 10 : 9;
                _metaLabel.style.color = new Color(0.76f, 0.84f, 0.92f, 0.95f);

                if (_scrollView != null)
                    _scrollView.style.marginTop = presentationMode ? 12f : 10f;

                EnsureVisualCount(totalItems);
                double now = EditorApplication.timeSinceStartup;
                for (int i = 0; i < totalItems; i++)
                    UpdateItemVisual(frame, _itemVisuals[i], i, now, totalItems);
            }

            private void EnsureVisualCount(int totalItems)
            {
                if (_itemsContainer == null)
                    return;

                while (_itemVisuals.Count > totalItems)
                {
                    int last = _itemVisuals.Count - 1;
                    _itemVisuals[last].Root.RemoveFromHierarchy();
                    _itemVisuals.RemoveAt(last);
                }

                while (_itemVisuals.Count < totalItems)
                {
                    var refs = CreateChecklistVisual();
                    _itemsContainer.Add(refs.Root);
                    _itemVisuals.Add(refs);
                }
            }

            private static VisibleAutomationChecklistVisualRefs CreateChecklistVisual()
            {
                var refs = new VisibleAutomationChecklistVisualRefs();
                refs.Root = new VisualElement { pickingMode = PickingMode.Ignore };
                refs.Root.style.flexDirection = FlexDirection.Row;
                refs.Root.style.alignItems = Align.Stretch;
                refs.Root.style.flexGrow = 1f;
                refs.Root.style.minHeight = VisibleAutomationChecklistCompactItemHeight;
                refs.Root.style.marginBottom = 6f;
                refs.Root.style.overflow = Overflow.Hidden;

                refs.Accent = new VisualElement { pickingMode = PickingMode.Ignore };
                refs.Accent.style.width = 4f;
                refs.Accent.style.flexShrink = 0f;
                refs.Root.Add(refs.Accent);

                var content = new VisualElement { pickingMode = PickingMode.Ignore };
                content.style.flexDirection = FlexDirection.Column;
                content.style.flexGrow = 1f;
                content.style.paddingLeft = 9f;
                content.style.paddingRight = 8f;
                content.style.paddingTop = 7f;
                content.style.paddingBottom = 5f;
                refs.Root.Add(content);

                var topRow = new VisualElement { pickingMode = PickingMode.Ignore };
                topRow.style.flexDirection = FlexDirection.Row;
                topRow.style.alignItems = Align.FlexStart;
                topRow.style.flexGrow = 1f;
                content.Add(topRow);

                refs.Glyph = new Label { pickingMode = PickingMode.Ignore };
                refs.Glyph.style.width = 20f;
                refs.Glyph.style.minWidth = 20f;
                refs.Glyph.style.marginRight = 6f;
                refs.Glyph.style.unityFontStyleAndWeight = FontStyle.Bold;
                refs.Glyph.style.unityTextAlign = TextAnchor.UpperCenter;
                refs.Glyph.style.whiteSpace = WhiteSpace.NoWrap;
                topRow.Add(refs.Glyph);

                refs.Text = new Label { pickingMode = PickingMode.Ignore };
                refs.Text.style.flexGrow = 1f;
                refs.Text.style.whiteSpace = WhiteSpace.Normal;
                refs.Text.style.unityTextAlign = TextAnchor.UpperLeft;
                refs.Text.style.marginRight = 6f;
                topRow.Add(refs.Text);

                refs.Badge = new VisualElement { pickingMode = PickingMode.Ignore };
                refs.Badge.style.minWidth = 52f;
                refs.Badge.style.height = 18f;
                refs.Badge.style.justifyContent = Justify.Center;
                refs.Badge.style.alignItems = Align.Center;
                refs.Badge.style.paddingLeft = 6f;
                refs.Badge.style.paddingRight = 6f;
                refs.Badge.style.flexShrink = 0f;
                topRow.Add(refs.Badge);

                refs.BadgeLabel = new Label { pickingMode = PickingMode.Ignore };
                refs.BadgeLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
                refs.BadgeLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
                refs.BadgeLabel.style.whiteSpace = WhiteSpace.NoWrap;
                refs.Badge.Add(refs.BadgeLabel);

                refs.StepLabel = new Label { pickingMode = PickingMode.Ignore };
                refs.StepLabel.style.marginTop = 3f;
                refs.StepLabel.style.whiteSpace = WhiteSpace.NoWrap;
                refs.StepLabel.style.unityTextAlign = TextAnchor.LowerLeft;
                content.Add(refs.StepLabel);
                return refs;
            }

            private static void UpdateItemVisual(in Frame frame, VisibleAutomationChecklistVisualRefs refs, int itemIndex, double now, int totalItems)
            {
                string itemLabel = frame.ChecklistItems[itemIndex];
                var itemState = frame.ChecklistStates[itemIndex];
                double changedAt = itemIndex < frame.ChecklistStateChangedAt.Length
                    ? frame.ChecklistStateChangedAt[itemIndex]
                    : now;
                double stateAgeSeconds = Mathf.Max(0f, (float)(now - changedAt));

                GetVisibleAutomationChecklistItemPalette(
                    itemState,
                    stateAgeSeconds,
                    now,
                    frame.PresentationMode,
                    out Color backgroundColor,
                    out Color borderColor,
                    out Color accentColor,
                    out Color textColor,
                    out Color badgeColor,
                    out Color badgeTextColor,
                    out Color glyphColor);

                refs.Root.style.backgroundColor = backgroundColor;
                ApplyBorder(refs.Root, borderColor);
                refs.Root.style.minHeight = frame.PresentationMode ? 48f : VisibleAutomationChecklistCompactItemHeight;
                refs.Root.style.marginBottom = itemIndex < totalItems - 1 ? 6f : 0f;
                refs.Accent.style.backgroundColor = accentColor;
                refs.Glyph.text = GetVisibleAutomationChecklistItemGlyph(itemState);
                refs.Glyph.style.fontSize = frame.PresentationMode ? 16 : 14;
                refs.Glyph.style.color = glyphColor;

                refs.Text.text = itemLabel;
                refs.Text.style.fontSize = frame.PresentationMode ? 12 : 11;
                refs.Text.style.color = textColor;

                refs.Badge.style.backgroundColor = badgeColor;
                refs.BadgeLabel.text = GetVisibleAutomationChecklistItemStatusLabel(itemState);
                refs.BadgeLabel.style.fontSize = frame.PresentationMode ? 9 : 8;
                refs.BadgeLabel.style.color = badgeTextColor;

                refs.StepLabel.text = $"Step {itemIndex + 1}";
                refs.StepLabel.style.fontSize = frame.PresentationMode ? 9 : 8;
                refs.StepLabel.style.color = new Color(0.72f, 0.78f, 0.86f, 0.92f);
            }
        }

        private sealed class VisibleAutomationCompletionReviewOverlayWindow : VisibleAutomationOverlayPopupWindowBase
        {
            private VisualElement _panel;
            private VisualElement _accent;
            private Label _titleLabel;
            private Label _messageLabel;
            private Label _hintLabel;
            private Button _finishButton;

            internal Action Acknowledge { private get; set; }

            public void CreateGUI()
            {
                rootVisualElement.style.backgroundColor = new Color(0f, 0f, 0f, 0f);
                rootVisualElement.style.paddingLeft = 0f;
                rootVisualElement.style.paddingRight = 0f;
                rootVisualElement.style.paddingTop = 0f;
                rootVisualElement.style.paddingBottom = 0f;

                _panel = new VisualElement();
                _panel.style.flexDirection = FlexDirection.Column;
                _panel.style.flexGrow = 1f;
                _panel.style.overflow = Overflow.Hidden;
                rootVisualElement.Add(_panel);

                _accent = new VisualElement();
                _accent.style.height = 5f;
                _panel.Add(_accent);

                var body = new VisualElement();
                body.style.flexDirection = FlexDirection.Column;
                body.style.flexGrow = 1f;
                body.style.paddingLeft = 18f;
                body.style.paddingRight = 18f;
                body.style.paddingTop = 16f;
                body.style.paddingBottom = 16f;
                _panel.Add(body);

                _titleLabel = new Label();
                _titleLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
                _titleLabel.style.fontSize = 15;
                _titleLabel.style.color = Color.white;
                _titleLabel.style.whiteSpace = WhiteSpace.Normal;
                body.Add(_titleLabel);

                _messageLabel = new Label();
                _messageLabel.style.marginTop = 10f;
                _messageLabel.style.whiteSpace = WhiteSpace.Normal;
                _messageLabel.style.flexGrow = 1f;
                _messageLabel.style.color = new Color(0.92f, 0.96f, 0.99f, 1f);
                _messageLabel.style.fontSize = 12;
                body.Add(_messageLabel);

                _hintLabel = new Label();
                _hintLabel.style.marginTop = 10f;
                _hintLabel.style.color = new Color(0.77f, 0.84f, 0.91f, 0.96f);
                _hintLabel.style.fontSize = 10;
                _hintLabel.style.whiteSpace = WhiteSpace.Normal;
                body.Add(_hintLabel);

                _finishButton = new Button(() => Acknowledge?.Invoke())
                {
                    text = "Accept and close"
                };
                _finishButton.style.marginTop = 14f;
                _finishButton.style.height = 28f;
                _finishButton.style.unityFontStyleAndWeight = FontStyle.Bold;
                body.Add(_finishButton);
            }

            internal void Sync(in Frame frame, Rect rect)
            {
                ShowOverlayWindow(rect);
                if (_panel == null)
                    return;

                _panel.style.backgroundColor = new Color(0.06f, 0.09f, 0.12f, 0.98f);
                ApplyBorder(_panel, new Color(0.24f, 0.53f, 0.62f, 0.98f));
                _accent.style.backgroundColor = new Color(0.22f, 0.74f, 0.83f, 1f);

                _titleLabel.text = string.IsNullOrWhiteSpace(frame.ReviewTitle)
                    ? "Visible smoke results ready"
                    : frame.ReviewTitle;
                _messageLabel.text = frame.ReviewMessage ?? string.Empty;

                _hintLabel.text = "Review the overlays before exiting, then click Accept and close to approve this visible smoke run.";
            }
        }
    }

    internal static class ASMLiteSmokePresentationText
    {
        internal static string Progress(int stepIndex, int totalSteps)
        {
            if (stepIndex > 0 && totalSteps > 0)
                return $"Step {stepIndex}/{totalSteps}";

            if (stepIndex > 0)
                return $"Step {stepIndex}";

            return string.Empty;
        }

        internal static string Status(VisibleAutomationOverlayState state)
        {
            switch (state)
            {
                case VisibleAutomationOverlayState.Success:
                    return "PASSED";
                case VisibleAutomationOverlayState.Failure:
                    return "FAILED";
                case VisibleAutomationOverlayState.Warning:
                    return "NOTICE";
                default:
                    return "RUNNING";
            }
        }
    }
}
