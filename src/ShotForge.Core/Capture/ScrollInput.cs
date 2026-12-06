using System.ComponentModel;
using System.Runtime.InteropServices;
using static ShotForge.Core.Capture.NativeMethods;

namespace ShotForge.Core.Capture;

/// <summary>Synthesizes mouse-wheel input for the scrolling capture.</summary>
public static class ScrollInput
{
    private const int WheelDelta = 120;

    /// <summary>Moves the cursor to the point (so the window under it receives the wheel) and scrolls down.</summary>
    /// <remarks>
    /// Sends <paramref name="notches"/> separate standard wheel clicks (delta 120 each), not one event with a larger
    /// delta. Browsers and most editors honor the delta size, but frameworks such as WPF's ScrollViewer scroll a fixed
    /// number of lines per wheel event whatever its delta, so only separate clicks scroll proportionally everywhere.
    /// </remarks>
    public static void WheelDownAt(int screenX, int screenY, int notches)
    {
        if (notches < 1) throw new ArgumentOutOfRangeException(nameof(notches));

        SetCursorPos(screenX, screenY);

        var inputs = new INPUT[notches];
        for (int i = 0; i < notches; i++)
        {
            inputs[i] = new INPUT
            {
                type = INPUT_MOUSE,
                mi = new MOUSEINPUT
                {
                    // Negative wheel data scrolls toward the end of the document.
                    mouseData = unchecked((uint)-WheelDelta),
                    dwFlags = MOUSEEVENTF_WHEEL,
                },
            };
        }

        uint sent = SendInput((uint)notches, inputs, Marshal.SizeOf<INPUT>());
        if (sent != notches)
            throw new Win32Exception(Marshal.GetLastWin32Error(),
                $"SendInput delivered {sent} of {notches} scroll events (blocked by a higher-privilege window?).");
    }
}
