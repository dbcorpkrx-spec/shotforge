using System.ComponentModel;
using System.Runtime.InteropServices;
using ShotForge.Core.Geometry;
using ShotForge.Core.Imaging;
using static ShotForge.Core.Capture.NativeMethods;

namespace ShotForge.Core.Capture;

/// <summary>
/// Screen capture through GDI BitBlt into a DIB section. The calling process must be
/// per-monitor DPI aware (the app manifest does this) so every coordinate here is a physical pixel.
/// </summary>
public static class ScreenCapturer
{
    /// <summary>Bounding box of all monitors, in physical pixels. Its origin is negative when a monitor sits left of or above the primary.</summary>
    public static RectI VirtualScreen => new(
        GetSystemMetrics(SM_XVIRTUALSCREEN), GetSystemMetrics(SM_YVIRTUALSCREEN),
        GetSystemMetrics(SM_CXVIRTUALSCREEN), GetSystemMetrics(SM_CYVIRTUALSCREEN));

    public static RectI MonitorFromCursor()
    {
        if (!GetCursorPos(out POINT cursor))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "GetCursorPos failed.");
        return MonitorContaining(cursor.X, cursor.Y);
    }

    public static RectI MonitorContaining(int x, int y)
    {
        IntPtr monitor = MonitorFromPoint(new POINT { X = x, Y = y }, MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "GetMonitorInfo failed.");
        return new RectI(info.rcMonitor.Left, info.rcMonitor.Top,
            info.rcMonitor.Right - info.rcMonitor.Left, info.rcMonitor.Bottom - info.rcMonitor.Top);
    }

    public static PixelBuffer Capture(RectI area) => Capture(area.X, area.Y, area.Width, area.Height);

    public static PixelBuffer Capture(int x, int y, int width, int height)
    {
        if (width <= 0 || height <= 0)
            throw new ArgumentException($"Capture area {width}x{height} is empty.");

        IntPtr screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "GetDC(screen) failed.");

        IntPtr memoryDc = IntPtr.Zero, dib = IntPtr.Zero, previous = IntPtr.Zero;
        try
        {
            memoryDc = CreateCompatibleDC(screenDc);
            if (memoryDc == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateCompatibleDC failed.");

            var info = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = width,
                    biHeight = -height, // negative = top-down rows, matching PixelBuffer layout
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0,
                },
            };
            dib = CreateDIBSection(screenDc, ref info, 0, out IntPtr bits, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero || bits == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"CreateDIBSection failed for {width}x{height}.");

            previous = SelectObject(memoryDc, dib);

            // CAPTUREBLT includes layered (semi-transparent) windows, which a plain SRCCOPY would skip.
            if (!BitBlt(memoryDc, 0, 0, width, height, screenDc, x, y, SRCCOPY | CAPTUREBLT))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "BitBlt failed.");

            var buffer = new PixelBuffer(width, height);
            Marshal.Copy(bits, buffer.Data, 0, buffer.Data.Length);

            // GDI leaves the alpha byte undefined (usually 0); force opaque so PNG export is not transparent.
            for (int i = 3; i < buffer.Data.Length; i += 4) buffer.Data[i] = 255;
            return buffer;
        }
        finally
        {
            if (previous != IntPtr.Zero) SelectObject(memoryDc, previous);
            if (dib != IntPtr.Zero) DeleteObject(dib);
            if (memoryDc != IntPtr.Zero) DeleteDC(memoryDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }
}
