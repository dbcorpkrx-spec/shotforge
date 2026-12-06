using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ShotForge.App.Services;

/// <summary>
/// Applies Windows 10/11 dark titlebar and subtle caption/border colors via DWM so every window blends
/// seamlessly with ShotForge's dark studio theme without breaking native Snap Layouts or DPI scaling.
/// </summary>
internal static class WindowBackdrop
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWA_CAPTION_COLOR = 35;

    // COLORREF is 0x00BBGGRR: #202226 -> 0x00262220, #3F4147 -> 0x0047413F
    private const int CaptionColor = 0x00262220;
    private const int BorderColor = 0x0047413F;

    public static void Apply(Window window)
    {
        window.SourceInitialized += (_, _) => ApplyHandle(new WindowInteropHelper(window).Handle);
        if (new WindowInteropHelper(window).Handle is var hwnd && hwnd != IntPtr.Zero)
            ApplyHandle(hwnd);
    }

    private static void ApplyHandle(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        int dark = 1;
        _ = DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

        if (Environment.OSVersion.Version.Build >= 22000)
        {
            int caption = CaptionColor;
            int border = BorderColor;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
            _ = DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref border, sizeof(int));
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
