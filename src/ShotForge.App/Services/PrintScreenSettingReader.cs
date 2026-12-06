using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using ShotForge.Core.Hotkeys;

namespace ShotForge.App.Services;

internal static class PrintScreenSettingReader
{
    private const string SubKeyPath = @"Control Panel\Keyboard";
    private const string ValueName = "PrintScreenKeyForSnippingEnabled";
    private const uint WM_SETTINGCHANGE = 0x001A;
    private static readonly IntPtr HWND_BROADCAST = new(0xFFFF);

    /// <summary>Reads the Windows option that makes Print Screen open the snipping tool.</summary>
    public static PrintScreenSetting Read()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(SubKeyPath);
            return PrintScreenAdvisor.FromRegistryValue(key?.GetValue(ValueName));
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return PrintScreenSetting.Unknown;
        }
    }

    /// <summary>
    /// Disables the Windows "Use the Print screen button to open screen capture" option in HKCU so bare PrintScreen
    /// reaches ShotForge instead of opening the Windows Snipping Tool.
    /// </summary>
    public static bool TryDisableWindowsSnipping()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.CreateSubKey(SubKeyPath, writable: true);
            if (key is null) return false;
            key.SetValue(ValueName, 0, RegistryValueKind.DWord);
            SendNotifyMessage(HWND_BROADCAST, WM_SETTINGCHANGE, IntPtr.Zero, SubKeyPath);
            return true;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            ErrorLog.Write(ex, "Não foi possível desativar a captura do PrintScreen do Windows no Registro");
            return false;
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SendNotifyMessage(IntPtr hWnd, uint msg, IntPtr wParam, string lParam);
}
