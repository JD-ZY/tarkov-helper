using System.Text;
using System.Text.RegularExpressions;
using OpenCvSharp;
using TarkovHelper.Core;
using Tesseract;

namespace TarkovHelper.App;

// Reads the list of extracts the game shows at the top right of the screen,
// at the start of a raid and on a double-tap of O. Only looks at pixels.
//
// Measured on real 1920x1080 captures. The panel sits against the right edge:
// a green header, then a row for each extract with a time column on the right.
public sealed class ExtractListReader : IDisposable
{
    // Distances from the top and right edges on a screen 1080 pixels high.
    private const int PanelLeft = 575;
    private const int TimeColumnLeft = 144;
    private const int HeaderBottom = 60;
    private const int FirstRowMiddle = 86;

    // The part of the screen that holds the longest list, and the part that
    // shows whether there is one. Both are sizes from the top right corner.
    public static OpenCvSharp.Size PanelSize(int screenHeight) => Scaled(PanelLeft, 860, screenHeight);
    public static OpenCvSharp.Size HeaderSize(int screenHeight) => Scaled(PanelLeft, HeaderBottom, screenHeight);

    private static OpenCvSharp.Size Scaled(int width, int height, int screenHeight) =>
        new(width * screenHeight / 1080, height * screenHeight / 1080);

    private readonly TesseractEngine _engine;

    public ExtractListReader(string tessdataPath)
    {
        _engine = new TesseractEngine(tessdataPath, "eng", EngineMode.Default);
    }

    // Whether the green header is there at full strength. It's darker while
    // the list fades in or out, when the text is harder to read.
    public static bool IsListShowing(Mat headerBgr)
    {
        var scale = headerBgr.Width / (double)PanelLeft;

        // The strip above the header's own text, which is plain green.
        using var strip = new Mat(headerBgr, new OpenCvSharp.Rect((int)(8 * scale), (int)(6 * scale), (int)(410 * scale), (int)(8 * scale)));
        using var hsv = strip.CvtColor(ColorConversionCodes.BGR2HSV);
        using var green = hsv.InRange(new Scalar(36, 200, 140), new Scalar(45, 255, 230));
        return Cv2.CountNonZero(green) >= strip.Width * strip.Height * 0.9;
    }

    // Empty when only part of the list is there, which is how it opens and
    // closes: the rows slide up behind the header. Extracts that have closed,
    // such as a car that's left, have a red label and are left out.
    public List<ExtractListRow> Read(Mat panelBgr)
    {
        var scale = panelBgr.Width / (double)PanelLeft;
        using var gray = panelBgr.CvtColor(ColorConversionCodes.BGR2GRAY);
        using var bold = FindBoldInk(gray, scale);
        using var ink = FindInk(gray, scale);

        var rows = new List<ExtractListRow>();

        // Each kind of ink loses a label now and then where the other doesn't.
        var middles = FindRows(bold, scale);
        middles.AddRange(FindRows(ink, scale).Where(m => middles.All(other => Math.Abs(other - m) > 10 * scale)).ToList());
        if (!middles.Concat(FindClosedRows(panelBgr, scale)).Any(m => IsFirstRow(m, scale)))
        {
            return rows;
        }

        foreach (var middle in middles.Order())
        {
            var top = Math.Max(0, middle - (int)(16 * scale));
            var bottom = Math.Min(ink.Height, middle + (int)(16 * scale));
            var area = OpenCvSharp.Rect.FromLTRB((int)(8 * scale), top, (int)((PanelLeft - TimeColumnLeft - 4) * scale), bottom);
            var readings = new[] { ParseRow(ReadLine(ink, area)), ParseRow(ReadLine(bold, area)) }.Where(r => r.Success).ToList();
            if (readings.Count == 0)
            {
                continue;
            }

            // Part of the way through sliding, the third row can be where the first belongs.
            if (rows.Count == 0 && IsFirstRow(middle, scale) && readings.All(r => r.Groups["number"].Value[0] is >= '2' and <= '9'))
            {
                return new();
            }

            var time = OpenCvSharp.Rect.FromLTRB((int)((PanelLeft - TimeColumnLeft + 6) * scale), top, ink.Width - (int)(4 * scale), bottom);
            rows.Add(new ExtractListRow(
                readings[0].Groups["name"].Value,
                IsScav: !readings[0].Groups["kind"].Value.StartsWith("F", StringComparison.OrdinalIgnoreCase),
                IsUncertain: HasQuestionMarks(bold, time, scale),
                OtherReading: readings.Count > 1 ? readings[1].Groups["name"].Value : null));
        }

        return rows;
    }

    private static bool IsFirstRow(int middle, double scale) => Math.Abs(middle - FirstRowMiddle * scale) <= 6 * scale;

    private static List<int> FindClosedRows(Mat panelBgr, double scale)
    {
        using var red = panelBgr.InRange(new Scalar(0, 0, 100), new Scalar(75, 75, 255));
        using var ink = new Mat();
        Cv2.BitwiseNot(red, ink);
        return FindRows(ink, scale);
    }

    // "EXFIL01 Crossroads" for a PMC, "EXIT01 ..." for a Scav. Anything else
    // is a transit, or a note about what an extract needs.
    private static Match ParseRow(string text) => Regex.Match(
        text, @"^\W*E[XK](?<kind>F|[IL1]T)\S*?(?<number>\S)\s+(?<name>.+)$", RegexOptions.IgnoreCase);

    // The middle of each row, going by the letters of its bold label.
    private static List<int> FindRows(Mat ink, double scale)
    {
        var labels = OpenCvSharp.Rect.FromLTRB((int)(10 * scale), (int)(HeaderBottom * scale), (int)(115 * scale), ink.Height);
        var rows = new List<List<OpenCvSharp.Rect>>();
        foreach (var letter in FindShapes(ink, labels, scale).OrderBy(b => b.Y))
        {
            if (rows.Count > 0 && letter.Y - rows[^1][0].Y <= 4 * scale)
            {
                rows[^1].Add(letter);
            }
            else
            {
                rows.Add(new() { letter });
            }
        }

        return rows.Where(r => r.Count >= 4).Select(r => (int)r.Average(b => b.Y + b.Height / 2.0)).ToList();
    }

    // "??:??:??" where a time would be. An extract that's about to close has a
    // real time there, "0:00:54", which is one character shorter.
    private static bool HasQuestionMarks(Mat bold, OpenCvSharp.Rect area, double scale)
    {
        var marks = FindShapes(bold, area, scale);
        return marks.Count is >= 4 and <= 7 && marks.Max(m => m.Right) - marks.Min(m => m.Left) >= 90 * scale;
    }

    // Everything the size of a capital letter, on the whole panel's scale.
    private static List<OpenCvSharp.Rect> FindShapes(Mat ink, OpenCvSharp.Rect area, double scale)
    {
        using var crop = new Mat(ink, area);
        using var dark = crop.Threshold(128, 255, ThresholdTypes.BinaryInv);
        using var labels = new Mat();
        using var stats = new Mat();
        using var centroids = new Mat();
        var count = Cv2.ConnectedComponentsWithStats(dark, labels, stats, centroids);
        return Enumerable.Range(1, count - 1)
            .Select(i => new OpenCvSharp.Rect(
                area.X + stats.At<int>(i, 0), area.Y + stats.At<int>(i, 1), stats.At<int>(i, 2), stats.At<int>(i, 3)))
            .Where(b => b.Height >= 10 * scale && b.Height <= 24 * scale && b.Width >= 2 * scale && b.Width <= 20 * scale)
            .ToList();
    }

    // Black on white. The extract names are thin and grey, so what shows
    // through the panel can be nearly as bright. But text is all narrow
    // strokes, and anything broader is taken away here.
    private static Mat FindInk(Mat gray, double scale)
    {
        var size = (int)Math.Max(5, 9 * scale);
        using var strokes = gray.MorphologyEx(MorphTypes.TopHat, Mat.Ones(size, size, MatType.CV_8UC1));
        return Darken(strokes, 25, 95);
    }

    // The labels and times are bold and brighter than even a white sky is
    // behind the panel. The sky does show in full between rows, as long lines.
    private static Mat FindBoldInk(Mat gray, double scale)
    {
        using var lines = gray.MorphologyEx(MorphTypes.Open, Mat.Ones(1, (int)Math.Max(5, 20 * scale), MatType.CV_8UC1));
        using var brightLines = lines.Threshold(130, 255, ThresholdTypes.Binary);
        using var text = new Mat();
        Cv2.Subtract(gray, brightLines, text);
        return Darken(text, 85, 150);
    }

    // White up to faintest, black from strongest.
    private static Mat Darken(Mat gray, double faintest, double strongest)
    {
        var ink = new Mat();
        var slope = 255 / (strongest - faintest);
        gray.ConvertTo(ink, MatType.CV_8UC1, -slope, 255 + faintest * slope);
        return ink;
    }

    private string ReadLine(Mat ink, OpenCvSharp.Rect area)
    {
        using var crop = new Mat(ink, area);
        using var large = new Mat();
        Cv2.Resize(crop, large, new OpenCvSharp.Size(), 3, 3, InterpolationFlags.Cubic);
        using var pix = Pix.LoadFromMemory(large.ImEncode(".png"));
        using var page = _engine.Process(pix, PageSegMode.SingleLine);
        using var symbol = page.GetIterator();
        symbol.Begin();

        var text = new StringBuilder();
        do
        {
            var read = symbol.GetText(PageIteratorLevel.Symbol);
            if (symbol.IsAtBeginningOf(PageIteratorLevel.Word) && text.Length > 0)
            {
                text.Append(' ');
            }

            // The font's zero has a stroke through it, which gets taken for
            // a 2 or an @. Unlike a 2, it's closed.
            var isZero = read is "@" || (read is "2" && symbol.TryGetBoundingBox(PageIteratorLevel.Symbol, out var box) &&
                HasHole(large, OpenCvSharp.Rect.FromLTRB(box.X1, box.Y1, box.X2, box.Y2)));
            text.Append(isZero ? "0" : read);
        }
        while (symbol.Next(PageIteratorLevel.Symbol));

        return text.ToString().Trim();
    }

    private static bool HasHole(Mat ink, OpenCvSharp.Rect character)
    {
        using var crop = new Mat(ink, character);
        using var dark = crop.Threshold(128, 255, ThresholdTypes.BinaryInv);
        Cv2.FindContours(dark, out _, out var outlines, RetrievalModes.CComp, ContourApproximationModes.ApproxSimple);
        return outlines.Any(o => o.Parent >= 0);
    }

    public void Dispose() => _engine.Dispose();
}
