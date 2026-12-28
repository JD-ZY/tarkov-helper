using OpenCvSharp;
using TarkovHelper.Core;
using Tesseract;

namespace TarkovHelper.App;

// Reads the objective rows of the quest that's open on the game's quest
// screen, and the pop-ups about quest progress in a raid. Like ItemTooltipReader, it only ever looks at pixels on screen.
//
// The rows are found by colour: each is a wide, flat bar, dark teal once the
// step is done and dark grey until then. Measured on real 1920x1080 captures,
// where nothing else but a few loading screens and menus looks like that, and
// those have no text that matches a quest step.
public sealed class QuestScreenReader : IDisposable
{
    // Blue, green, red: about (36, 30, 17) and (47, 45, 42) as measured, with
    // room for a brighter display.
    private static readonly Scalar MinDoneBar = new(24, 20, 6);
    private static readonly Scalar MaxDoneBar = new(56, 48, 31);
    private static readonly Scalar MinOpenBar = new(34, 34, 32);
    private static readonly Scalar MaxOpenBar = new(70, 68, 66);

    // The tick after a finished step is cyan: far more blue than red. The
    // text and icons are grey, so theirs are nearly equal.
    private const double MinTickBlueOverRed = 70;

    private readonly TesseractEngine _engine;

    public QuestScreenReader(string tessdataPath)
    {
        _engine = new TesseractEngine(tessdataPath, "eng", EngineMode.Default);
    }

    // The part of the screen ReadPopups needs: this fraction of its width and
    // height, from the bottom right.
    public const double PopupCorner = 0.4;

    // The lines of text in the notification strips at the bottom right. Each
    // one has a yellow icon at a fixed distance from the edge, so without one
    // there there's nothing to read, which is nearly always.
    public List<string> ReadPopups(Mat cornerBgr, int screenHeight)
    {
        var scale = screenHeight / 1080.0; // measured at 1920x1080
        using var hsv = cornerBgr.CvtColor(ColorConversionCodes.BGR2HSV);
        using var yellow = hsv.InRange(new Scalar(18, 130, 150), new Scalar(35, 255, 255));
        using var joined = yellow.Dilate(Mat.Ones(3, 3, MatType.CV_8UC1));

        var lines = new List<string>();
        foreach (var contour in Cv2.FindContoursAsArray(joined, RetrievalModes.External, ContourApproximationModes.ApproxSimple))
        {
            var icon = Cv2.BoundingRect(contour);
            var fromRight = (cornerBgr.Width - icon.X) / scale;
            if (icon.Width < 10 * scale || icon.Width > 20 * scale || icon.Height < 10 * scale || icon.Height > 20 * scale ||
                fromRight is < 480 or > 500)
            {
                continue;
            }

            var left = icon.Right + (int)(4 * scale);
            var top = Math.Max(0, icon.Top + icon.Height / 2 - (int)(13 * scale));
            var bottom = Math.Min(cornerBgr.Height, top + (int)(26 * scale));
            lines.AddRange(ReadLines(cornerBgr, OpenCvSharp.Rect.FromLTRB(left, top, cornerBgr.Width, bottom), PageSegMode.SingleLine));
        }

        return lines;
    }

    // TextAbove is everything written above the first row, top to bottom,
    // which is where the quest's name is. Both are empty when there are no
    // rows on screen.
    public (List<QuestScreenRow> Rows, List<string> TextAbove) Read(Mat screenBgr)
    {
        var bars = FindBars(screenBgr);
        if (bars.Count == 0)
        {
            return (new(), new());
        }

        var rows = bars.Select(bar => ReadRow(screenBgr, bar.Box, bar.IsDone)).ToList();

        var first = bars[0].Box;
        var above = new OpenCvSharp.Rect(first.X, 0, first.Width, first.Y);
        return (rows, above.Height > 0 ? ReadLines(screenBgr, above, PageSegMode.SparseText) : new());
    }

    private static List<(OpenCvSharp.Rect Box, bool IsDone)> FindBars(Mat screenBgr)
    {
        var bars = new List<(OpenCvSharp.Rect Box, bool IsDone)>();
        using var smooth = screenBgr.Blur(new OpenCvSharp.Size(3, 3));
        foreach (var (min, max, isDone) in new[] { (MinDoneBar, MaxDoneBar, true), (MinOpenBar, MaxOpenBar, false) })
        {
            using var mask = smooth.InRange(min, max);
            using var labels = new Mat();
            using var stats = new Mat();
            using var centroids = new Mat();
            var count = Cv2.ConnectedComponentsWithStats(mask, labels, stats, centroids, PixelConnectivity.Connectivity4);
            for (var i = 1; i < count; i++) // 0 is everything outside the mask
            {
                var box = new OpenCvSharp.Rect(stats.At<int>(i, 0), stats.At<int>(i, 1), stats.At<int>(i, 2), stats.At<int>(i, 3));
                var filled = stats.At<int>(i, 4) / (double)(box.Width * box.Height);
                if (box.Width >= screenBgr.Width * 0.25 && box.Width >= box.Height * 10 && filled >= 0.6 &&
                    box.Height >= screenBgr.Height * 0.025 && box.Height <= screenBgr.Height * 0.09)
                {
                    bars.Add((box, isDone));
                }
            }
        }

        // A quest's rows are all the same width and start at the same place,
        // which rules out the odd menu header in a similar colour. If that
        // leaves a choice, the header is the one higher up.
        return bars
            .GroupBy(b => bars.First(other => Math.Abs(other.Box.X - b.Box.X) <= 3 && Math.Abs(other.Box.Width - b.Box.Width) <= 6))
            .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Max(b => b.Box.Y))
            .FirstOrDefault()?
            .OrderBy(b => b.Box.Y).ToList() ?? new();
    }

    private QuestScreenRow ReadRow(Mat screenBgr, OpenCvSharp.Rect bar, bool isDoneColour)
    {
        using var row = new Mat(screenBgr, bar);
        using var blue = row.ExtractChannel(0);
        using var red = row.ExtractChannel(2);
        using var blueOverRed = new Mat();
        Cv2.Subtract(blue, red, blueOverRed);
        using var tickMask = blueOverRed.Threshold(MinTickBlueOverRed, 255, ThresholdTypes.Binary);
        var hasTick = Cv2.CountNonZero(tickMask) >= bar.Height / 3;

        // Leave the tick out, or it gets read as a letter.
        var textWidth = hasTick ? Cv2.BoundingRect(tickMask).X : bar.Width;
        var text = textWidth > bar.Height
            ? string.Join(' ', ReadLines(screenBgr, bar with { Width = textWidth }, PageSegMode.SingleLine))
            : string.Empty;

        return new QuestScreenRow(text, hasTick == isDoneColour ? hasTick : null);
    }

    private List<string> ReadLines(Mat screenBgr, OpenCvSharp.Rect area, PageSegMode layout)
    {
        // Tesseract does best with large, dark text on a light background.
        using var crop = new Mat(screenBgr, area);
        using var gray = crop.CvtColor(ColorConversionCodes.BGR2GRAY);
        using var large = new Mat();
        Cv2.Resize(gray, large, new OpenCvSharp.Size(), 3, 3, InterpolationFlags.Cubic);
        using var inverted = new Mat();
        Cv2.BitwiseNot(large, inverted);

        using var pix = Pix.LoadFromMemory(inverted.ImEncode(".png"));
        lock (_engine) // pop-ups and the quest screen can be read at once
        {
            using var page = _engine.Process(pix, layout);
            return page.GetText().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        }
    }

    public void Dispose() => _engine.Dispose();
}
