using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;

namespace TarkovHelper.App;

// Things WPF can't do with windows: showing one without taking the keyboard
// away from the game, and letting clicks through.
internal static class WindowTools
{
    private const string GameWindowTitle = "EscapeFromTarkov";

    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x20;
    private const int WsExToolWindow = 0x80;
    private const int WsExNoActivate = 0x08000000;

    private static readonly IntPtr HwndTopmost = new(-1);
    private static readonly IntPtr HwndNotTopmost = new(-2);
    private const uint SwpNoSize = 0x1;
    private const uint SwpNoMove = 0x2;
    private const uint SwpNoActivate = 0x10;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr window, StringBuilder text, int maxCount);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr window, int index, int value);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);

    // The game's window, if it's the one in front.
    public static IntPtr? FindGameInFront()
    {
        var window = GetForegroundWindow();
        var title = new StringBuilder(64);
        GetWindowText(window, title, title.Capacity);
        return title.ToString() == GameWindowTitle ? window : null;
    }

    // Where a window is, in pixels.
    public static Int32Rect? PlaceOf(IntPtr window) =>
        GetWindowRect(window, out var rect) ? new Int32Rect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top) : null;

    // Clicks and keys go to whatever is behind it, and it can't take focus.
    public static void MakeClickThrough(Window window)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        SetWindowLong(handle, GwlExStyle, GetWindowLong(handle, GwlExStyle) | WsExTransparent | WsExNoActivate | WsExToolWindow);
    }

    // Puts a window over the others and leaves the one being used alone.
    public static void RaiseWithoutFocus(Window window)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        SetWindowPos(handle, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
        if (!window.Topmost)
        {
            SetWindowPos(handle, HwndNotTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
        }
    }

    // Moves a window to a spot given in pixels.
    public static void MoveTo(Window window, int x, int y) =>
        SetWindowPos(new WindowInteropHelper(window).EnsureHandle(), HwndTopmost, x, y, 0, 0, SwpNoSize | SwpNoActivate);
}
