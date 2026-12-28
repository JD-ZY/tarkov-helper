using System.Runtime.InteropServices;
using System.Windows.Forms;
using OpenCvSharp;
using ScreenCapture.NET;

namespace TarkovHelper.App;

// Captures a small screen region via DXGI Desktop Duplication (through the
// ScreenCapture.NET library), replacing System.Drawing.Graphics.CopyFromScreen.
//
// Real bug this exists to fix, confirmed via direct user testing: CopyFromScreen
// is a GDI BitBlt-based API, and BitBlt does not reliably observe content from
// apps using DirectX's modern "flip model" presentation (the default for
// essentially all current games, including EFT in Borderless Windowed mode) -
// it can return STALE compositor content instead of the live frame. This was
// reproduced directly: a diagnostic capture returned a File Explorer window
// that the user confirmed was NOT on screen at capture time - the game was the
// only thing visible, but GDI returned old cached content from that screen
// region instead. DXGI Desktop Duplication reads from the same live
// GPU-composited surface the OS itself uses, which is Microsoft's documented
// fix for this exact class of bug (the same underlying mechanism
// Windows.Graphics.Capture uses, which OBS/Discord/Game Bar are built on).
public sealed class DxgiScreenCapture : IDisposable
{
    private const int MaxCaptureAttempts = 5;

    private readonly DX11ScreenCaptureService _service = new();
    private readonly Dictionary<string, (Display Display, IScreenCapture Capture)> _capturesByDeviceName = new();

    // Finds/creates a capture pipeline for whichever physical display
    // contains the given point (global virtual-desktop coordinates, same
    // space as Cursor.Position), and captures a square region of the
    // given size centered on that point, clamped to the display's own
    // bounds. Returns null if no display contains the point (shouldn't
    // normally happen - the cursor is always on some display) or if the
    // capture itself fails.
    public Mat? CaptureRegionAroundPoint(System.Drawing.Point globalPoint, int regionSize) =>
        CaptureRegionAroundPoint(globalPoint, regionSize, regionSize);

    // The whole of whichever display contains the point.
    public Mat? CaptureScreenAt(System.Drawing.Point globalPoint) =>
        CaptureRegionAroundPoint(globalPoint, int.MaxValue, int.MaxValue);

    // Real bug this overload fixes: EFT's item tooltips can be wider than
    // the original fixed 500x500 square capture - confirmed directly
    // against a real capture where a long tooltip ("Monstrum Tactical
    // Compact Prism Scope 2x32") was clipped at the capture's right edge,
    // so its border never closed into a detectable rectangle at all (the
    // right-side border line was simply outside what was captured).
    // Lets a caller request a WIDER region than tall, since tooltips grow
    // horizontally with longer item names, not vertically - cheaper than
    // just squaring up the whole capture area to the same width.
    public Mat? CaptureRegionAroundPoint(System.Drawing.Point globalPoint, int regionWidth, int regionHeight)
    {
        var screen = Screen.FromPoint(globalPoint);
        var (display, capture) = GetOrCreateCapture(screen);

        // Convert the global cursor position into this display's own
        // local coordinate space - ScreenCapture.NET's RegisterCaptureZone
        // (and the underlying DXGI output) addresses pixels relative to
        // the display's own top-left corner, not the virtual desktop's,
        // confirmed against the real DX11ScreenCaptureService source
        // (output.Description.DesktopCoordinates is display-local internally,
        // Display itself exposes no absolute offset - Screen.Bounds is the
        // join key, via matching DeviceName, e.g. "\\.\DISPLAY1").
        var localX = globalPoint.X - screen.Bounds.X;
        var localY = globalPoint.Y - screen.Bounds.Y;

        var left = Math.Clamp(localX - regionWidth / 2, 0, Math.Max(0, display.Width - regionWidth));
        var top = Math.Clamp(localY - regionHeight / 2, 0, Math.Max(0, display.Height - regionHeight));
        var width = Math.Min(regionWidth, display.Width);
        var height = Math.Min(regionHeight, display.Height);

        return Capture(capture, left, top, width, height);
    }

    // The bottom right corner of the display showing the window, as a
    // fraction of its size. Also says how tall the whole display is.
    public (Mat? Corner, int ScreenHeight) CaptureBottomRight(IntPtr window, double fraction)
    {
        var (display, capture) = GetOrCreateCapture(Screen.FromHandle(window));
        var width = (int)(display.Width * fraction);
        var height = (int)(display.Height * fraction);
        return (Capture(capture, display.Width - width, display.Height - height, width, height), display.Height);
    }

    // A piece of the top right corner of the display showing the window. Its
    // size depends on how tall the display is.
    public Mat? CaptureTopRight(IntPtr window, Func<int, OpenCvSharp.Size> sizeFor)
    {
        var (display, capture) = GetOrCreateCapture(Screen.FromHandle(window));
        var size = sizeFor(display.Height);
        var width = Math.Min(size.Width, display.Width);
        return Capture(capture, display.Width - width, 0, width, Math.Min(size.Height, display.Height));
    }

    // One at a time: the pop-up check runs in the background, item lookup and
    // the quest screen on the UI thread.
    private readonly object _captureLock = new();

    private Mat? Capture(IScreenCapture capture, int left, int top, int width, int height)
    {
        lock (_captureLock)
        {
            return CaptureLocked(capture, left, top, width, height);
        }
    }

    private static Mat? CaptureLocked(IScreenCapture capture, int left, int top, int width, int height)
    {
        var zone = capture.RegisterCaptureZone(left, top, width, height);

        try
        {
            // Windows often has no frame ready right after the capture is
            // opened, which made the first lookup after starting the app fail.
            for (var attempt = 1; !capture.CaptureScreen(); attempt++)
            {
                if (attempt == MaxCaptureAttempts)
                {
                    return null;
                }

                Thread.Sleep(15);
            }

            using var zoneLock = zone.Lock();

            // The rest of the pipeline (ItemGridDetector, ItemIconMatcher)
            // works on BGR; captured pixels are always BGRA. Copied a row at
            // a time rather than pixel by pixel because this runs on the UI
            // thread, where the mouse hook lives too - a slow full-screen
            // copy here would make the mouse stutter.
            using var bgra = new Mat(zone.Height, zone.Width, MatType.CV_8UC4);
            var pixels = zone.RawBuffer.ToArray();
            for (var y = 0; y < zone.Height; y++)
            {
                Marshal.Copy(pixels, y * zone.Stride, bgra.Ptr(y), zone.Width * 4);
            }

            return bgra.CvtColor(ColorConversionCodes.BGRA2BGR);
        }
        finally
        {
            capture.UnregisterCaptureZone(zone);
        }
    }

    private (Display, IScreenCapture) GetOrCreateCapture(Screen screen)
    {
        lock (_captureLock)
        {
            return GetOrCreateCaptureLocked(screen);
        }
    }

    private (Display, IScreenCapture) GetOrCreateCaptureLocked(Screen screen)
    {
        if (_capturesByDeviceName.TryGetValue(screen.DeviceName, out var existing))
        {
            return existing;
        }

        // GetGraphicsCards()/GetDisplays() must be re-enumerated to find the
        // Display whose DeviceName matches this WinForms Screen - there's no
        // direct lookup by name in ScreenCapture.NET's API.
        foreach (var graphicsCard in _service.GetGraphicsCards())
        {
            foreach (var display in _service.GetDisplays(graphicsCard))
            {
                if (display.DeviceName != screen.DeviceName)
                {
                    continue;
                }

                var capture = _service.GetScreenCapture(display);
                var result = (display, (IScreenCapture)capture);
                _capturesByDeviceName[screen.DeviceName] = result;
                return result;
            }
        }

        throw new InvalidOperationException($"No DXGI display found matching '{screen.DeviceName}'.");
    }

    public void Dispose() => _service.Dispose();
}
