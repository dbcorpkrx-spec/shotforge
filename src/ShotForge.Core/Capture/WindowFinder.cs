using System.Runtime.InteropServices;
using ShotForge.Core.Geometry;
using static ShotForge.Core.Capture.NativeMethods;

namespace ShotForge.Core.Capture;

/// <summary>Finds the top-level window under a screen point, for "click a window to capture it".</summary>
public static class WindowFinder
{
    /// <summary>
    /// Visible bounds of every normal top-level window, top-most first, skipping the handles in
    /// <paramref name="ignore"/> (the capture overlay itself). Take the snapshot before showing the
    /// overlay and reuse it for every mouse move; enumerating windows per mouse event would be wasteful.
    /// Uses DWM extended frame bounds so the invisible resize border of Windows 10/11 is excluded.
    /// </summary>
    public static IReadOnlyList<RectI> Snapshot(ISet<IntPtr>? ignore = null)
    {
        var windows = new List<RectI>();

        // EnumWindows walks the Z-order from top to bottom.
        EnumWindows((hwnd, _) =>
        {
            if (ignore is not null && ignore.Contains(hwnd)) return true;
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;
            if (IsCloaked(hwnd)) return true;

            long exStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            if ((exStyle & WS_EX_TOOLWINDOW) != 0 || (exStyle & WS_EX_NOACTIVATE) != 0) return true;

            RectI? bounds = GetVisibleBounds(hwnd);
            if (bounds is { Width: >= 4, Height: >= 4 }) windows.Add(bounds.Value);
            return true;
        }, IntPtr.Zero);

        return windows;
    }

    /// <summary>The top-most window of a snapshot that contains the point, or null.</summary>
    public static RectI? FromPoint(IReadOnlyList<RectI> snapshot, int x, int y)
    {
        foreach (RectI window in snapshot)
            if (window.Contains(x, y)) return window;
        return null;
    }

    private static bool IsCloaked(IntPtr hwnd) =>
        DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    private static RectI? GetVisibleBounds(IntPtr hwnd)
    {
        RECT rect;
        bool dwmOk = DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out rect, Marshal.SizeOf<RECT>()) == 0;
        if (!dwmOk && !GetWindowRect(hwnd, out rect)) return null;
        return new RectI(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
    }
}
