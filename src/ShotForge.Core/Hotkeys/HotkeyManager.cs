using System.Windows.Interop;
using static ShotForge.Core.Capture.NativeMethods;

namespace ShotForge.Core.Hotkeys;

/// <summary>
/// Registers system-wide hotkeys with RegisterHotKey on a hidden message-only window.
/// Create and dispose on the UI thread: WM_HOTKEY is delivered to the thread that owns the window.
/// </summary>
public sealed class HotkeyManager : IDisposable
{
    private const int HWND_MESSAGE = -3;

    private readonly HwndSource _source;
    private readonly Dictionary<int, Action> _handlers = new();
    private int _nextId = 0x5F00;

    public HotkeyManager()
    {
        var parameters = new HwndSourceParameters("ShotForgeHotkeys")
        {
            ParentWindow = new IntPtr(HWND_MESSAGE),
            WindowStyle = 0,
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
    }

    /// <summary>
    /// Returns the registration id, or null when another program already owns the combination.
    /// Pass the id to <see cref="Unregister"/> to release it.
    /// </summary>
    public int? Register(HotkeyGesture gesture, Action handler)
    {
        int id = _nextId++;
        if (!RegisterHotKey(_source.Handle, id, gesture.Modifiers | MOD_NOREPEAT, gesture.VirtualKey))
            return null;
        _handlers[id] = handler;
        return id;
    }

    public void Unregister(int id)
    {
        if (_handlers.Remove(id)) UnregisterHotKey(_source.Handle, id);
    }

    private IntPtr WndProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WM_HOTKEY && _handlers.TryGetValue(wParam.ToInt32(), out Action? action))
        {
            handled = true;
            action();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        foreach (int id in _handlers.Keys.ToList()) UnregisterHotKey(_source.Handle, id);
        _handlers.Clear();
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}
