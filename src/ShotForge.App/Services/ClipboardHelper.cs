using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace ShotForge.App.Services;

/// <summary>What a non-destructive look at the clipboard found.</summary>
public sealed record ClipboardProbe(bool Free, string? Holder);

/// <summary>
/// Copies text and images to the Windows clipboard reliably.
///
/// The clipboard is shared with every other program, and clipboard managers (Ditto, Windows clipboard history, remote-desktop
/// sync, vendor utilities bundled with laptops) open it the instant its content changes. WPF's <c>Clipboard.SetText</c> sets the
/// data and then flushes it with OleFlushClipboard; if a manager has the clipboard open at that moment the flush throws
/// CLIPBRD_E_CANT_OPEN, <b>even though the data was already copied</b>. Treating that exception as "copy failed" is wrong in both
/// directions, so:
///  - text goes through the plain Win32 API (open, set, close) with short retries, which a manager's brief hold cannot break;
///  - on any failure the clipboard content is checked before reporting a failure;
///  - a failure names the program holding the clipboard, so the user can act on it.
/// </summary>
internal static class ClipboardHelper
{
    private const uint CF_UNICODETEXT = 13;
    private const uint GMEM_MOVEABLE = 0x0002;
    private const int HWND_MESSAGE = -3;
    private const int TextAttempts = 60;       // x 35 ms ≈ 2 s
    private const int ImageAttempts = 8;

    private static HwndSource? _owner;

    /// <summary>Why the most recent copy failed, in words the user can act on; null after a success.</summary>
    public static string? LastFailure { get; private set; }

    public static bool TrySetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        LastFailure = null;

        if (SetUnicodeTextWin32(text)) return true;

        // The Win32 route failed (the clipboard stayed open by someone else for the whole retry window). One last check:
        // a manager that grabbed it may still have left our text in place.
        if (TextIsOnClipboard(text)) { LastFailure = null; return true; }

        LastFailure = Describe("texto");
        return false;
    }

    public static bool TrySetImage(BitmapSource image)
    {
        LastFailure = null;

        for (int attempt = 0; attempt < ImageAttempts; attempt++)
        {
            try
            {
                Clipboard.SetImage(image);
                return true;
            }
            catch (COMException)
            {
                // CLIPBRD_E_CANT_OPEN is also thrown when the flush loses a race with a clipboard manager but the image
                // is already in place. Look before retrying (and before telling the user the copy failed).
                if (ImageIsOnClipboard(image)) return true;
                Thread.Sleep(40 * (attempt + 1));
            }
        }

        LastFailure = Describe("imagem");
        return false;
    }

    /// <summary>Opens and closes the clipboard without reading or changing it, to see whether someone is holding it.</summary>
    public static ClipboardProbe Probe()
    {
        IntPtr owner = OwnerHandle();
        string? holder = null;
        for (int attempt = 0; attempt < 12; attempt++)
        {
            if (OpenClipboard(owner))
            {
                CloseClipboard();
                return new ClipboardProbe(true, null);
            }
            holder ??= HolderName();
            Thread.Sleep(50);
        }
        return new ClipboardProbe(false, holder);
    }

    // ------------------------------------------------------------------ Win32 text path

    private static bool SetUnicodeTextWin32(string text)
    {
        IntPtr owner = OwnerHandle();

        for (int attempt = 0; attempt < TextAttempts; attempt++)
        {
            if (OpenClipboard(owner))
            {
                try
                {
                    return PutText(text);
                }
                finally
                {
                    CloseClipboard();
                }
            }
            Thread.Sleep(35);
        }
        return false;
    }

    /// <summary>Must be called with the clipboard open. On success the system owns the memory block.</summary>
    private static bool PutText(string text)
    {
        if (!EmptyClipboard()) return false;

        int bytes = (text.Length + 1) * sizeof(char); // + terminating NUL
        IntPtr block = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)bytes);
        if (block == IntPtr.Zero) return false;

        IntPtr pointer = GlobalLock(block);
        if (pointer == IntPtr.Zero)
        {
            GlobalFree(block);
            return false;
        }

        try
        {
            Marshal.Copy(text.ToCharArray(), 0, pointer, text.Length);
            Marshal.WriteInt16(pointer, text.Length * sizeof(char), 0);
        }
        finally
        {
            GlobalUnlock(block);
        }

        if (SetClipboardData(CF_UNICODETEXT, block) == IntPtr.Zero)
        {
            GlobalFree(block); // ownership was not transferred
            return false;
        }
        return true;
    }

    // ------------------------------------------------------------------ verification and diagnosis

    private static bool TextIsOnClipboard(string text)
    {
        try { return Clipboard.ContainsText() && Clipboard.GetText() == text; }
        catch (COMException) { return false; }
    }

    private static bool ImageIsOnClipboard(BitmapSource expected)
    {
        try
        {
            if (!Clipboard.ContainsImage()) return false;
            BitmapSource? onClipboard = Clipboard.GetImage();
            return onClipboard is not null
                && onClipboard.PixelWidth == expected.PixelWidth
                && onClipboard.PixelHeight == expected.PixelHeight;
        }
        catch (COMException) { return false; }
    }

    private static string Describe(string what)
    {
        string? holder = HolderName();
        return holder is null
            ? $"Não foi possível copiar o {what}: a área de transferência continuou ocupada por outro programa."
            : $"Não foi possível copiar o {what}: a área de transferência continuou ocupada pelo programa “{holder}”. " +
              "Feche-o ou desative a captura da área de transferência nele e tente de novo.";
    }

    /// <summary>The name of the process that currently has the clipboard open, if Windows will say.</summary>
    private static string? HolderName()
    {
        try
        {
            IntPtr window = GetOpenClipboardWindow();
            if (window == IntPtr.Zero) return null;

            GetWindowThreadProcessId(window, out uint processId);
            if (processId == 0) return null;
            using Process process = Process.GetProcessById((int)processId);
            return process.ProcessName;
        }
        catch (ArgumentException) { return null; }          // the process ended meanwhile
        catch (InvalidOperationException) { return null; }
    }

    /// <summary>
    /// A real window must own the clipboard while it is open: with a null owner, EmptyClipboard succeeds but the following
    /// SetClipboardData fails. A hidden message-only window is enough.
    /// </summary>
    private static IntPtr OwnerHandle()
    {
        _owner ??= new HwndSource(new HwndSourceParameters("ShotForgeClipboardOwner")
        {
            ParentWindow = new IntPtr(HWND_MESSAGE),
            WindowStyle = 0,
        });
        return _owner.Handle;
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(IntPtr newOwner);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern bool EmptyClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetClipboardData(uint format, IntPtr memory);
    [DllImport("user32.dll")] private static extern IntPtr GetOpenClipboardWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalFree(IntPtr memory);
}
