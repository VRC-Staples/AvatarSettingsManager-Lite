using System;
using System.IO;
using System.Linq;
using ASMLite.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using static ASMLite.Editor.ASMLiteWindow;

namespace ASMLite.Tests.Editor
{
    // Created by the optional smoke host, never by ordinary window rendering.
    internal sealed class ASMLiteSmokePresentation
    {
        private string _visibleAutomationOverlayTitle = string.Empty;
        private string _visibleAutomationOverlayStep = string.Empty;
        private int _visibleAutomationOverlayStepIndex;
        private int _visibleAutomationOverlayTotalSteps;
        private VisibleAutomationOverlayState _visibleAutomationOverlayState = VisibleAutomationOverlayState.Running;
        private bool _visibleAutomationOverlayPresentationMode;
        private string[] _visibleAutomationChecklistItems = Array.Empty<string>();
        private VisibleAutomationChecklistItemState[] _visibleAutomationChecklistStates = Array.Empty<VisibleAutomationChecklistItemState>();
        private double[] _visibleAutomationChecklistStateChangedAt = Array.Empty<double>();
        private bool _visibleAutomationCompletionReviewVisible;
        private bool _visibleAutomationCompletionReviewAcknowledged;
        private string _visibleAutomationCompletionReviewTitle = string.Empty;
        private string _visibleAutomationCompletionReviewMessage = string.Empty;
        private string _visibleAutomationExternalOverlayStatePath = string.Empty;
        private string _visibleAutomationExternalOverlayAckPath = string.Empty;
        private string _visibleAutomationExternalOverlaySessionId = string.Empty;
        private int _visibleAutomationCompletionReviewRequestId;
        private ASMLiteSmokePresentationPublisher _externalPublisher = new ASMLiteSmokePresentationPublisher();
        private string _visibleAutomationExternalOverlayLastAckPayload = string.Empty;

        private readonly EditorWindow _owner;
        private readonly ASMLiteSmokeDisplayLayout _displayLayout;
        private readonly ASMLiteSmokePopupRenderer _popupRenderer;
        private bool _disposed;

        internal ASMLiteSmokePresentation(ASMLiteWindow owner)
        {
            _owner = owner;
            _displayLayout = new ASMLiteSmokeDisplayLayout(owner);
            _popupRenderer = new ASMLiteSmokePopupRenderer(_displayLayout, AcknowledgeVisibleAutomationCompletionReview);
            RegisterVisibleAutomationOverlayGeometryCallback();
            EditorApplication.update += HandleVisibleAutomationOverlayAnimationTick;
        }

        internal ASMLiteWindowSmokeCallbacks CreateCallbacks(Action dispose)
        {
            return new ASMLiteWindowSmokeCallbacks
            {
                ConfigureExternalOverlay = ConfigureExternalVisibleAutomationOverlay,
                SetOverlayStatus = SetVisibleAutomationOverlayStatus,
                ClearOverlay = ClearVisibleAutomationOverlay,
                ShowCompletionReview = ShowVisibleAutomationCompletionReview,
                AcknowledgeCompletionReview = AcknowledgeVisibleAutomationCompletionReview,
                IsCompletionReviewVisible = IsVisibleAutomationCompletionReviewVisibleForAutomation,
                WasCompletionReviewAcknowledged = WasVisibleAutomationCompletionReviewAcknowledgedForAutomation,
                GetHostSnapshot = GetVisibleAutomationOverlayHostSnapshotForTesting,
                ReadExternalState = GetVisibleAutomationExternalOverlayStateForTesting,
                ConsumeExternalAcknowledgement = TryConsumeVisibleAutomationExternalOverlayAcknowledgementForTesting,
                Refresh = () => RefreshVisibleAutomationOverlayVisuals(),
                Dispose = dispose,
            };
        }

        internal void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            EditorApplication.update -= HandleVisibleAutomationOverlayAnimationTick;
            UnregisterVisibleAutomationOverlayGeometryCallback();
            ClearVisibleAutomationOverlay();
            DeleteVisibleAutomationExternalOverlayAckFile();
        }

        internal VisibleAutomationExternalOverlayStateDocument GetPresentationState()
        {
            bool hasAnyOverlay = HasAnyVisibleAutomationOverlay();
            return new VisibleAutomationExternalOverlayStateDocument
            {
                sessionId = _visibleAutomationExternalOverlaySessionId,
                sessionActive = hasAnyOverlay,
                presentationMode = _visibleAutomationOverlayPresentationMode,
                title = _visibleAutomationOverlayTitle ?? string.Empty,
                step = _visibleAutomationOverlayStep ?? string.Empty,
                stepIndex = _visibleAutomationOverlayStepIndex,
                totalSteps = _visibleAutomationOverlayTotalSteps,
                state = _visibleAutomationOverlayState.ToString(),
                checklist = BuildVisibleAutomationExternalOverlayChecklist(),
                completionReviewVisible = _visibleAutomationCompletionReviewVisible,
                completionReviewRequestId = _visibleAutomationCompletionReviewRequestId,
                completionReviewTitle = _visibleAutomationCompletionReviewTitle ?? string.Empty,
                completionReviewMessage = _visibleAutomationCompletionReviewMessage ?? string.Empty,
                completionReviewAcknowledged = _visibleAutomationCompletionReviewAcknowledged,
            };
        }

        private void RegisterVisibleAutomationOverlayGeometryCallback()
        {
            if (_owner.rootVisualElement == null)
                return;

            _owner.rootVisualElement.UnregisterCallback<GeometryChangedEvent>(HandleVisibleAutomationOverlayGeometryChanged);
            _owner.rootVisualElement.RegisterCallback<GeometryChangedEvent>(HandleVisibleAutomationOverlayGeometryChanged);
        }

        private void UnregisterVisibleAutomationOverlayGeometryCallback()
        {
            _owner.rootVisualElement?.UnregisterCallback<GeometryChangedEvent>(HandleVisibleAutomationOverlayGeometryChanged);
        }

        private void HandleVisibleAutomationOverlayGeometryChanged(GeometryChangedEvent _)
        {
            RefreshVisibleAutomationOverlayVisuals();
        }

        private void HandleVisibleAutomationOverlayAnimationTick()
        {
            UpdateVisibleAutomationCompletionReviewState();

            if (!HasAnyVisibleAutomationOverlay())
                return;

            if (ShouldAnimateVisibleAutomationOverlay() || NeedsVisibleAutomationOverlayHostResync())
                RefreshVisibleAutomationOverlayVisuals();
        }

        private bool HasStatusOverlay => !string.IsNullOrWhiteSpace(_visibleAutomationOverlayStep);

        private bool HasAnyVisibleAutomationOverlay()
        {
            return HasStatusOverlay || HasVisibleAutomationChecklist() || _visibleAutomationCompletionReviewVisible;
        }

        private bool NeedsVisibleAutomationOverlayHostResync()
        {
            return _popupRenderer.NeedsResync(HasStatusOverlay, HasVisibleAutomationChecklist(), _visibleAutomationCompletionReviewVisible);
        }

        private bool RefreshVisibleAutomationOverlayVisuals()
        {
            bool hasStatusOverlay = HasStatusOverlay;
            bool hasChecklistOverlay = HasVisibleAutomationChecklist();
            bool hasAnyOverlay = hasStatusOverlay || hasChecklistOverlay || _visibleAutomationCompletionReviewVisible;

            SyncVisibleAutomationExternalOverlayState();
            if (UsesExternalVisibleAutomationOverlay() || !hasAnyOverlay || !ASMLiteSmokePopupRenderer.IsSupported)
            {
                _popupRenderer.CloseAll();
                return false;
            }

            _popupRenderer.Render(new ASMLiteSmokePopupRenderer.Frame
            {
                Title = _visibleAutomationOverlayTitle,
                Step = _visibleAutomationOverlayStep,
                StepIndex = _visibleAutomationOverlayStepIndex,
                TotalSteps = _visibleAutomationOverlayTotalSteps,
                State = _visibleAutomationOverlayState,
                PresentationMode = _visibleAutomationOverlayPresentationMode,
                ChecklistItems = _visibleAutomationChecklistItems,
                ChecklistStates = _visibleAutomationChecklistStates,
                ChecklistStateChangedAt = _visibleAutomationChecklistStateChangedAt,
                CompletedChecklistItems = CountChecklistItemsWithState(VisibleAutomationChecklistItemState.Completed),
                ReviewVisible = _visibleAutomationCompletionReviewVisible,
                ReviewTitle = _visibleAutomationCompletionReviewTitle,
                ReviewMessage = _visibleAutomationCompletionReviewMessage,
            }, hasStatusOverlay, hasChecklistOverlay);
            return true;
        }

        private bool UsesExternalVisibleAutomationOverlay()
        {
            return !string.IsNullOrWhiteSpace(_visibleAutomationExternalOverlayStatePath);
        }

        private void SyncVisibleAutomationExternalOverlayState()
        {
            if (!UsesExternalVisibleAutomationOverlay())
                return;

            var document = GetPresentationState();

            string semanticJson = JsonUtility.ToJson(document, true);
            try
            {
                _externalPublisher.Publish(_visibleAutomationExternalOverlayStatePath, semanticJson, ticks =>
                {
                    document.updatedUtcTicks = ticks;
                    return JsonUtility.ToJson(document, true);
                });
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ASM-Lite] Failed to write visible automation external overlay state: {ex.Message}");
            }
        }

        private VisibleAutomationExternalOverlayChecklistItem[] BuildVisibleAutomationExternalOverlayChecklist()
        {
            if (!HasVisibleAutomationChecklist())
                return Array.Empty<VisibleAutomationExternalOverlayChecklistItem>();

            var checklist = new VisibleAutomationExternalOverlayChecklistItem[_visibleAutomationChecklistItems.Length];
            for (int i = 0; i < _visibleAutomationChecklistItems.Length; i++)
            {
                checklist[i] = new VisibleAutomationExternalOverlayChecklistItem
                {
                    text = _visibleAutomationChecklistItems[i] ?? string.Empty,
                    state = i < _visibleAutomationChecklistStates.Length
                        ? _visibleAutomationChecklistStates[i].ToString()
                        : VisibleAutomationChecklistItemState.Pending.ToString(),
                };
            }

            return checklist;
        }

        private void DeleteVisibleAutomationExternalOverlayAckFile()
        {
            if (string.IsNullOrWhiteSpace(_visibleAutomationExternalOverlayAckPath))
                return;

            try
            {
                if (File.Exists(_visibleAutomationExternalOverlayAckPath))
                    File.Delete(_visibleAutomationExternalOverlayAckPath);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ASM-Lite] Failed to clear visible automation external overlay acknowledgement file: {ex.Message}");
            }
        }

        private bool TryConsumeVisibleAutomationExternalOverlayAcknowledgement()
        {
            if (!_visibleAutomationCompletionReviewVisible
                || !UsesExternalVisibleAutomationOverlay()
                || string.IsNullOrWhiteSpace(_visibleAutomationExternalOverlayAckPath)
                || !File.Exists(_visibleAutomationExternalOverlayAckPath))
            {
                return false;
            }

            try
            {
                string json = File.ReadAllText(_visibleAutomationExternalOverlayAckPath);
                if (string.IsNullOrWhiteSpace(json)
                    || string.Equals(json, _visibleAutomationExternalOverlayLastAckPayload, StringComparison.Ordinal))
                {
                    return false;
                }

                _visibleAutomationExternalOverlayLastAckPayload = json;
                var acknowledgement = JsonUtility.FromJson<VisibleAutomationExternalOverlayAckDocument>(json);
                if (acknowledgement == null
                    || !acknowledgement.acknowledged
                    || !string.Equals(acknowledgement.sessionId, _visibleAutomationExternalOverlaySessionId, StringComparison.Ordinal)
                    || acknowledgement.completionReviewRequestId != _visibleAutomationCompletionReviewRequestId)
                {
                    return false;
                }

                DeleteVisibleAutomationExternalOverlayAckFile();
                AcknowledgeVisibleAutomationCompletionReview();
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ASM-Lite] Failed to read visible automation external overlay acknowledgement: {ex.Message}");
                return false;
            }
        }

        private bool HasVisibleAutomationChecklist()
        {
            return _visibleAutomationChecklistItems != null && _visibleAutomationChecklistItems.Length > 0;
        }

        internal bool ShouldAnimateVisibleAutomationOverlay()
        {
            if (_visibleAutomationOverlayPresentationMode)
                return false;

            if (!string.IsNullOrWhiteSpace(_visibleAutomationOverlayStep)
                && _visibleAutomationOverlayState == VisibleAutomationOverlayState.Running)
                return true;

            if (!HasVisibleAutomationChecklist())
                return false;

            double now = EditorApplication.timeSinceStartup;
            for (int i = 0; i < _visibleAutomationChecklistStates.Length; i++)
            {
                if (_visibleAutomationChecklistStates[i] == VisibleAutomationChecklistItemState.Active)
                    return true;

                if (i < _visibleAutomationChecklistStateChangedAt.Length
                    && now - _visibleAutomationChecklistStateChangedAt[i] < 1.1d)
                    return true;
            }

            return false;
        }

        private int CountChecklistItemsWithState(VisibleAutomationChecklistItemState state)
        {
            if (_visibleAutomationChecklistStates == null)
                return 0;

            int count = 0;
            for (int i = 0; i < _visibleAutomationChecklistStates.Length; i++)
            {
                if (_visibleAutomationChecklistStates[i] == state)
                    count++;
            }

            return count;
        }

        // The visible-smoke tests query this palette through the presentation test surface.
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
            ASMLiteSmokePopupRenderer.GetVisibleAutomationChecklistItemPalette(
                state, stateAgeSeconds, now, presentationMode,
                out backgroundColor, out borderColor, out accentColor, out textColor,
                out badgeColor, out badgeTextColor, out glyphColor);
        }

        internal VisibleAutomationOverlayHostSnapshot GetVisibleAutomationOverlayHostSnapshotForTesting()
        {
            if (UsesExternalVisibleAutomationOverlay())
                RefreshVisibleAutomationOverlayVisuals();
            else if (NeedsVisibleAutomationOverlayHostResync())
                RefreshVisibleAutomationOverlayVisuals();

            Rect screenBounds = _displayLayout.GetSnapshotBounds();

            if (UsesExternalVisibleAutomationOverlay())
            {
                return new VisibleAutomationOverlayHostSnapshot(
                    VisibleAutomationOverlayHostKind.ExternalPythonProcess,
                    screenBounds,
                    false,
                    default,
                    false,
                    default,
                    false,
                    default,
                    _displayLayout.UsingHostWindowFallbackBounds,
                    _visibleAutomationExternalOverlayStatePath,
                    _visibleAutomationExternalOverlayAckPath,
                    File.Exists(_visibleAutomationExternalOverlayStatePath));
            }

            var (status, checklist, review) = _popupRenderer.GetWindowRects();
            return new VisibleAutomationOverlayHostSnapshot(
                VisibleAutomationOverlayHostKind.DetachedAuxiliaryWindows,
                screenBounds,
                status.HasValue,
                status.GetValueOrDefault(),
                checklist.HasValue,
                checklist.GetValueOrDefault(),
                review.HasValue,
                review.GetValueOrDefault(),
                _displayLayout.UsingHostWindowFallbackBounds,
                _visibleAutomationExternalOverlayStatePath,
                _visibleAutomationExternalOverlayAckPath,
                false);
        }

        internal VisibleAutomationExternalOverlayStateDocument GetVisibleAutomationExternalOverlayStateForTesting()
        {
            if (!UsesExternalVisibleAutomationOverlay() || string.IsNullOrWhiteSpace(_visibleAutomationExternalOverlayStatePath))
                return null;

            if (!File.Exists(_visibleAutomationExternalOverlayStatePath))
                return null;

            try
            {
                string json = File.ReadAllText(_visibleAutomationExternalOverlayStatePath);
                if (string.IsNullOrWhiteSpace(json))
                    return null;

                return JsonUtility.FromJson<VisibleAutomationExternalOverlayStateDocument>(json);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ASM-Lite] Failed to read visible automation external overlay state for testing: {ex.Message}");
                return null;
            }
        }

        internal bool TryConsumeVisibleAutomationExternalOverlayAcknowledgementForTesting()
        {
            return TryConsumeVisibleAutomationExternalOverlayAcknowledgement();
        }

        internal void ShowVisibleAutomationCompletionReview(string title = null, string message = null)
        {
            _visibleAutomationCompletionReviewTitle = string.IsNullOrWhiteSpace(title)
                ? "Visible smoke results ready"
                : title.Trim();
            _visibleAutomationCompletionReviewMessage = string.IsNullOrWhiteSpace(message)
                ? BuildVisibleAutomationCompletionReviewMessage()
                : message.Trim();
            _visibleAutomationCompletionReviewAcknowledged = false;
            _visibleAutomationCompletionReviewVisible = true;
            _visibleAutomationCompletionReviewRequestId++;
            _visibleAutomationExternalOverlayLastAckPayload = string.Empty;
            DeleteVisibleAutomationExternalOverlayAckFile();
            RefreshVisibleAutomationOverlayVisuals();
            _owner.Repaint();
        }

        internal void AcknowledgeVisibleAutomationCompletionReview()
        {
            _visibleAutomationCompletionReviewAcknowledged = true;
            _visibleAutomationCompletionReviewVisible = false;
            _popupRenderer.CloseReview();
            RefreshVisibleAutomationOverlayVisuals();
            _owner.Repaint();
        }

        internal bool IsVisibleAutomationCompletionReviewVisibleForAutomation()
        {
            return _visibleAutomationCompletionReviewVisible;
        }

        internal bool WasVisibleAutomationCompletionReviewAcknowledgedForAutomation()
        {
            return _visibleAutomationCompletionReviewAcknowledged;
        }

        private void UpdateVisibleAutomationCompletionReviewState()
        {
            if (TryConsumeVisibleAutomationExternalOverlayAcknowledgement())
                return;

            if (!_visibleAutomationCompletionReviewVisible)
                return;

            _popupRenderer.RepaintReview();
        }

        private string BuildVisibleAutomationCompletionReviewMessage()
        {
            int totalItems = _visibleAutomationChecklistItems?.Length ?? 0;
            int completedItems = CountChecklistItemsWithState(VisibleAutomationChecklistItemState.Completed);
            string progressText = ASMLiteSmokePresentationText.Progress(_visibleAutomationOverlayStepIndex, _visibleAutomationOverlayTotalSteps);
            string statusLabel = ASMLiteSmokePresentationText.Status(_visibleAutomationOverlayState);
            string summaryText = totalItems > 0
                ? $"Checklist complete: {completedItems}/{totalItems} steps finished."
                : "Checklist complete.";

            if (!string.IsNullOrWhiteSpace(progressText))
                return $"{statusLabel} • {progressText}\n{summaryText}\nReview the overlays, then click Accept and close when you are ready to approve this run.";

            return $"{statusLabel}\n{summaryText}\nReview the overlays, then click Accept and close when you are ready to approve this run.";
        }

        private void SetVisibleAutomationChecklistItems(string[] checklistItems)
        {
            if (checklistItems == null || checklistItems.Length == 0)
            {
                _visibleAutomationChecklistItems = Array.Empty<string>();
                _visibleAutomationChecklistStates = Array.Empty<VisibleAutomationChecklistItemState>();
                _visibleAutomationChecklistStateChangedAt = Array.Empty<double>();
                return;
            }

            var sanitized = checklistItems
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Select(item => item.Trim())
                .ToArray();

            bool sameItems = _visibleAutomationChecklistItems != null
                && sanitized.Length == _visibleAutomationChecklistItems.Length;
            if (sameItems)
            {
                for (int i = 0; i < sanitized.Length; i++)
                {
                    if (!string.Equals(sanitized[i], _visibleAutomationChecklistItems[i], StringComparison.Ordinal))
                    {
                        sameItems = false;
                        break;
                    }
                }
            }

            if (sameItems)
                return;

            _visibleAutomationChecklistItems = sanitized;
            _visibleAutomationChecklistStates = new VisibleAutomationChecklistItemState[sanitized.Length];
            _visibleAutomationChecklistStateChangedAt = new double[sanitized.Length];
            double now = EditorApplication.timeSinceStartup;
            for (int i = 0; i < sanitized.Length; i++)
                _visibleAutomationChecklistStateChangedAt[i] = now;
        }

        private void UpdateVisibleAutomationChecklistProgress(int stepIndex, VisibleAutomationOverlayState overlayState)
        {
            if (!HasVisibleAutomationChecklist())
                return;

            int clampedActiveIndex = Mathf.Clamp(stepIndex - 1, 0, _visibleAutomationChecklistItems.Length - 1);
            bool hasActiveIndex = stepIndex > 0 && _visibleAutomationChecklistItems.Length > 0;

            for (int i = 0; i < _visibleAutomationChecklistStates.Length; i++)
            {
                VisibleAutomationChecklistItemState desiredState;
                if (!hasActiveIndex)
                {
                    desiredState = overlayState == VisibleAutomationOverlayState.Success
                        ? VisibleAutomationChecklistItemState.Completed
                        : VisibleAutomationChecklistItemState.Pending;
                }
                else if (i < clampedActiveIndex)
                {
                    desiredState = VisibleAutomationChecklistItemState.Completed;
                }
                else if (i > clampedActiveIndex)
                {
                    desiredState = VisibleAutomationChecklistItemState.Pending;
                }
                else
                {
                    desiredState = overlayState switch
                    {
                        VisibleAutomationOverlayState.Success => VisibleAutomationChecklistItemState.Completed,
                        VisibleAutomationOverlayState.Failure => VisibleAutomationChecklistItemState.Failed,
                        VisibleAutomationOverlayState.Warning => VisibleAutomationChecklistItemState.Warning,
                        _ => VisibleAutomationChecklistItemState.Active,
                    };
                }

                if (_visibleAutomationChecklistStates[i] != desiredState)
                {
                    _visibleAutomationChecklistStates[i] = desiredState;
                    if (i < _visibleAutomationChecklistStateChangedAt.Length)
                        _visibleAutomationChecklistStateChangedAt[i] = EditorApplication.timeSinceStartup;
                }
            }
        }

        internal void ConfigureExternalVisibleAutomationOverlay(string statePath, string ackPath)
        {
            string normalizedStatePath = string.IsNullOrWhiteSpace(statePath)
                ? string.Empty
                : Path.GetFullPath(statePath.Trim());
            string normalizedAckPath = string.IsNullOrWhiteSpace(ackPath)
                ? string.Empty
                : Path.GetFullPath(ackPath.Trim());
            bool changed = !string.Equals(_visibleAutomationExternalOverlayStatePath, normalizedStatePath, StringComparison.Ordinal)
                || !string.Equals(_visibleAutomationExternalOverlayAckPath, normalizedAckPath, StringComparison.Ordinal);

            if (!changed
                && string.Equals(_visibleAutomationExternalOverlayStatePath, normalizedStatePath, StringComparison.Ordinal)
                && string.Equals(_visibleAutomationExternalOverlayAckPath, normalizedAckPath, StringComparison.Ordinal)
                && (!string.IsNullOrWhiteSpace(_visibleAutomationExternalOverlaySessionId) || string.IsNullOrWhiteSpace(normalizedStatePath)))
            {
                return;
            }

            _visibleAutomationExternalOverlayStatePath = normalizedStatePath;
            _visibleAutomationExternalOverlayAckPath = normalizedAckPath;
            _visibleAutomationExternalOverlaySessionId = string.IsNullOrWhiteSpace(normalizedStatePath)
                ? string.Empty
                : Guid.NewGuid().ToString("N");
            _externalPublisher = new ASMLiteSmokePresentationPublisher();
            _visibleAutomationExternalOverlayLastAckPayload = string.Empty;
            _visibleAutomationCompletionReviewRequestId = 0;
            DeleteVisibleAutomationExternalOverlayAckFile();
            RefreshVisibleAutomationOverlayVisuals();
        }

        internal void SetVisibleAutomationOverlayStatus(
            string title,
            string step,
            int stepIndex = 0,
            int totalSteps = 0,
            VisibleAutomationOverlayState state = VisibleAutomationOverlayState.Running,
            bool presentationMode = false,
            string[] checklistItems = null)
        {
            _visibleAutomationOverlayTitle = string.IsNullOrWhiteSpace(title)
                ? "ASM-Lite visible smoke test"
                : title.Trim();
            _visibleAutomationOverlayStep = string.IsNullOrWhiteSpace(step)
                ? string.Empty
                : step.Trim();
            _visibleAutomationOverlayStepIndex = Mathf.Max(0, stepIndex);
            _visibleAutomationOverlayTotalSteps = Mathf.Max(0, totalSteps);
            _visibleAutomationOverlayState = state;
            _visibleAutomationOverlayPresentationMode = presentationMode;

            if (checklistItems != null)
                SetVisibleAutomationChecklistItems(checklistItems);

            UpdateVisibleAutomationChecklistProgress(_visibleAutomationOverlayStepIndex, _visibleAutomationOverlayState);
            RefreshVisibleAutomationOverlayVisuals();
            _owner.Repaint();
        }

        internal void ClearVisibleAutomationOverlay()
        {
            _visibleAutomationOverlayTitle = string.Empty;
            _visibleAutomationOverlayStep = string.Empty;
            _visibleAutomationOverlayStepIndex = 0;
            _visibleAutomationOverlayTotalSteps = 0;
            _visibleAutomationOverlayState = VisibleAutomationOverlayState.Running;
            _visibleAutomationOverlayPresentationMode = false;
            _visibleAutomationChecklistItems = Array.Empty<string>();
            _visibleAutomationChecklistStates = Array.Empty<VisibleAutomationChecklistItemState>();
            _visibleAutomationChecklistStateChangedAt = Array.Empty<double>();
            _visibleAutomationCompletionReviewVisible = false;
            _visibleAutomationCompletionReviewAcknowledged = false;
            _visibleAutomationCompletionReviewTitle = string.Empty;
            _visibleAutomationCompletionReviewMessage = string.Empty;
            _displayLayout.ClearFallbackFlag();
            _popupRenderer.CloseAll();
            RefreshVisibleAutomationOverlayVisuals();
            _owner.Repaint();
        }
    }
}
