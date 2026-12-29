using System;
using System.Reflection;
using System.Runtime.InteropServices;
using UnityEditor;
using UnityEngine;

namespace ASMLite.Tests.Editor
{
    // Keeps detached popups anchored to the owner display, even when a popup takes focus.
    internal sealed class ASMLiteSmokeDisplayLayout
    {
        private const float VisibleAutomationScreenOverlayTopMargin = 18f;
        private const float VisibleAutomationScreenOverlaySideMargin = 18f;
        private const float VisibleAutomationScreenOverlayBottomMargin = 18f;
        private const float VisibleAutomationScreenChecklistWidthFactor = 0.25f;
        private const float VisibleAutomationScreenStatusMaxWidthFactor = 0.46f;
        private const float VisibleAutomationScreenStatusMinWidth = 420f;
        private const float VisibleAutomationScreenChecklistMinWidth = 260f;
        private const float VisibleAutomationScreenStatusHeight = 136f;
        private const float VisibleAutomationReviewPopupWidth = 440f;
        private const float VisibleAutomationReviewPopupHeight = 210f;

        private readonly EditorWindow _owner;
        private Rect _screenBounds;

        internal ASMLiteSmokeDisplayLayout(EditorWindow owner)
        {
            _owner = owner;
        }

        internal bool UsingHostWindowFallbackBounds { get; private set; }

        internal Rect GetSnapshotBounds()
        {
            if (HasCachedScreenBounds())
                return _screenBounds;

            TryGetScreenBounds(out Rect bounds);
            return bounds;
        }

        internal void ClearFallbackFlag()
        {
            UsingHostWindowFallbackBounds = false;
        }

        internal bool TryGetOverlayRects(bool presentationMode, out Rect statusRect, out Rect checklistRect)
        {
            statusRect = default;
            checklistRect = default;

            if (!TryGetScreenBounds(out Rect screenBounds))
                return false;

            float topMargin = VisibleAutomationScreenOverlayTopMargin;
            float sideMargin = VisibleAutomationScreenOverlaySideMargin;
            float bottomMargin = VisibleAutomationScreenOverlayBottomMargin;
            float availableWidth = Mathf.Max(680f, screenBounds.width - sideMargin * 2f);
            float availableHeight = Mathf.Max(360f, screenBounds.height - topMargin - bottomMargin);
            float checklistWidth = Mathf.Max(VisibleAutomationScreenChecklistMinWidth, availableWidth * VisibleAutomationScreenChecklistWidthFactor);
            checklistWidth = Mathf.Min(checklistWidth, availableWidth * 0.42f);
            float checklistX = screenBounds.xMax - sideMargin - checklistWidth;
            float checklistY = screenBounds.yMin + topMargin;
            float checklistHeight = availableHeight;

            float leftAvailableWidth = Mathf.Max(VisibleAutomationScreenStatusMinWidth, checklistX - sideMargin - screenBounds.xMin - sideMargin);
            float statusWidth = Mathf.Max(VisibleAutomationScreenStatusMinWidth, availableWidth * VisibleAutomationScreenStatusMaxWidthFactor);
            statusWidth = Mathf.Min(statusWidth, leftAvailableWidth);
            float statusHeight = presentationMode
                ? VisibleAutomationScreenStatusHeight + 12f
                : VisibleAutomationScreenStatusHeight;
            float statusX = screenBounds.xMin + sideMargin + Mathf.Max(0f, (leftAvailableWidth - statusWidth) * 0.5f);
            float statusY = screenBounds.yMin + topMargin;

            statusRect = new Rect(statusX, statusY, statusWidth, statusHeight);
            checklistRect = new Rect(checklistX, checklistY, checklistWidth, checklistHeight);
            return true;
        }

        internal bool TryGetReviewRect(out Rect reviewRect)
        {
            reviewRect = default;

            if (!TryGetScreenBounds(out Rect screenBounds))
                return false;

            float width = Mathf.Min(VisibleAutomationReviewPopupWidth, Mathf.Max(320f, screenBounds.width - VisibleAutomationScreenOverlaySideMargin * 2f));
            float height = Mathf.Min(VisibleAutomationReviewPopupHeight, Mathf.Max(180f, screenBounds.height - VisibleAutomationScreenOverlayTopMargin * 2f));
            float x = screenBounds.xMin + Mathf.Max(VisibleAutomationScreenOverlaySideMargin, (screenBounds.width - width) * 0.5f);
            float y = screenBounds.yMin + Mathf.Max(VisibleAutomationScreenOverlayTopMargin * 2f, (screenBounds.height - height) * 0.34f);
            x = Mathf.Min(x, screenBounds.xMax - VisibleAutomationScreenOverlaySideMargin - width);
            y = Mathf.Min(y, screenBounds.yMax - VisibleAutomationScreenOverlayBottomMargin - height);
            reviewRect = new Rect(x, y, width, height);
            return reviewRect.width > 0f && reviewRect.height > 0f;
        }

        private bool TryGetScreenBounds(out Rect screenBounds)
        {
            screenBounds = default;

            if (ShouldFreezeScreenBounds())
            {
                screenBounds = _screenBounds;
                return true;
            }

            UsingHostWindowFallbackBounds = false;

            Rect referenceRect = _owner.position;
            if (TryGetHostContainerScreenRect(out Rect hostContainerRect))
                referenceRect = hostContainerRect;

            if (referenceRect.width <= 0f || referenceRect.height <= 0f)
            {
                if (HasCachedScreenBounds())
                {
                    screenBounds = _screenBounds;
                    return true;
                }

                return false;
            }

            if (TryGetDisplayBoundsFromNativeWindow(referenceRect.center, out screenBounds))
            {
                _screenBounds = screenBounds;
                return true;
            }

            // Keep detached overlay windows as the only host model even when native
            // monitor lookup is unavailable by anchoring them to the owner window rect.
            UsingHostWindowFallbackBounds = true;
            screenBounds = referenceRect;
            _screenBounds = screenBounds;
            return true;
        }

        private bool HasCachedScreenBounds()
        {
            return _screenBounds.width > 0f && _screenBounds.height > 0f;
        }

        private bool ShouldFreezeScreenBounds()
        {
            return HasCachedScreenBounds()
                && EditorWindow.focusedWindow != _owner
                && !_owner.hasFocus;
        }

        private bool TryGetHostContainerScreenRect(out Rect screenRect)
        {
            screenRect = default;

            object hostView = typeof(EditorWindow)
                .GetField("m_Parent", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.GetValue(_owner);
            if (hostView == null)
                return false;

            if (TryReadRectMember(hostView, "screenPosition", out screenRect)
                || TryReadRectMember(hostView, "windowPosition", out screenRect)
                || TryReadRectMember(hostView, "position", out screenRect))
            {
                return screenRect.width > 0f && screenRect.height > 0f;
            }

            object containerWindow = hostView.GetType()
                .GetProperty("window", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                ?.GetValue(hostView, null);
            if (containerWindow == null)
                return false;

            if (TryReadRectMember(containerWindow, "position", out screenRect)
                || TryReadRectMember(containerWindow, "screenPosition", out screenRect)
                || TryReadRectMember(containerWindow, "windowPosition", out screenRect))
            {
                return screenRect.width > 0f && screenRect.height > 0f;
            }

            return false;
        }

        private static bool TryReadRectMember(object target, string memberName, out Rect rect)
        {
            rect = default;
            if (target == null || string.IsNullOrWhiteSpace(memberName))
                return false;

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            Type targetType = target.GetType();

            PropertyInfo property = targetType.GetProperty(memberName, flags);
            if (property != null && property.PropertyType == typeof(Rect))
            {
                rect = (Rect)property.GetValue(target, null);
                return true;
            }

            FieldInfo field = targetType.GetField(memberName, flags);
            if (field != null && field.FieldType == typeof(Rect))
            {
                rect = (Rect)field.GetValue(target);
                return true;
            }

            return false;
        }

        private static bool TryGetDisplayBoundsFromNativeWindow(Vector2 referencePoint, out Rect screenBounds)
        {
            screenBounds = default;

#if UNITY_EDITOR_WIN
            return TryGetWin32MonitorBounds(referencePoint, out screenBounds);
#else
            return false;
#endif
        }

#if UNITY_EDITOR_WIN
        private static bool TryGetWin32MonitorBounds(Vector2 referencePoint, out Rect screenBounds)
        {
            screenBounds = default;

            POINT point;
            point.x = (int)Mathf.Round(referencePoint.x);
            point.y = (int)Mathf.Round(referencePoint.y);
            IntPtr monitor = MonitorFromPoint(point, MONITOR_DEFAULTTONEAREST);
            if (monitor == IntPtr.Zero)
                return false;

            var monitorInfo = new MONITORINFO();
            monitorInfo.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
            if (!GetMonitorInfo(monitor, ref monitorInfo))
                return false;

            RECT workRect = monitorInfo.rcWork;
            screenBounds = new Rect(
                workRect.left,
                workRect.top,
                Mathf.Max(0, workRect.right - workRect.left),
                Mathf.Max(0, workRect.bottom - workRect.top));
            return screenBounds.width > 0f && screenBounds.height > 0f;
        }

        private const int MONITOR_DEFAULTTONEAREST = 2;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int left;
            public int top;
            public int right;
            public int bottom;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
#endif
    }
}
