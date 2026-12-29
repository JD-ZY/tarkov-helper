using System.Windows.Controls;
using System.Windows.Input;
using SkiaSharp;
using SkiaSharp.Views.Desktop;
using SkiaSharp.Views.WPF;
using TarkovHelper.Core;
using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

public enum QuestState
{
    Locked,
    CanStart,
    Active,
    Finished,
}

// Draws a quest tree that can be dragged around and zoomed.
public sealed class QuestTreeView : Grid
{
    private const float BoxWidth = 206;
    private const float BoxHeight = 46;
    private const float ColumnWidth = 254;
    private const float RowHeight = 60;
    private const float Margins = 24;

    private static readonly SKColor BoxColor = new(0x1C, 0x1F, 0x22);
    private static readonly SKColor LineColor = new(0x50, 0x57, 0x5C);
    private static readonly SKColor TextColor = new(0xE6, 0xE3, 0xD8);
    private static readonly SKColor DimColor = new(0xA3, 0xA4, 0x9C);
    private static readonly SKTypeface BodyFace = SKTypeface.FromFamilyName("Segoe UI") ?? SKTypeface.Default;

    private readonly SKElement _canvas = new();
    private QuestTree _tree = new();
    private Func<QuestTask, QuestState> _stateOf = _ => QuestState.Locked;
    private Func<QuestTask, string> _describe = _ => string.Empty;

    // The selected quest and everything before it.
    private HashSet<QuestTask> _way = new();
    private QuestTask? _selected;
    private float _scale = 1;
    private SKPoint _offset;
    private System.Windows.Point? _dragStart;
    private System.Windows.Point _dragLast;
    private bool _isDragging;
    private bool _isPlaced;

    public QuestTreeView()
    {
        Children.Add(_canvas);
        ClipToBounds = true;
        Background = System.Windows.Media.Brushes.Transparent;
        Cursor = Cursors.Hand;
        _canvas.PaintSurface += OnPaintSurface;
    }

    public event EventHandler<QuestTask?>? Selected;
    public event EventHandler<QuestTask>? Opened;

    public QuestTask? SelectedQuest => _selected;

    public static SKColor ColorOf(QuestState state) => state switch
    {
        QuestState.Finished => new(0x8F, 0xC0, 0x7B),
        QuestState.Active => new(0xD0, 0xBB, 0x7B),
        QuestState.CanStart => new(0x7D, 0xB4, 0xE6),
        _ => LineColor,
    };

    public void Show(QuestTree tree, Func<QuestTask, QuestState> stateOf, Func<QuestTask, string> describe, QuestTask? selected)
    {
        _tree = tree;
        _stateOf = stateOf;
        _describe = describe;
        _isPlaced = false;
        Select(selected);
    }

    // The canvas itself isn't made bigger with the rest of the window, which
    // would only stretch the picture. Everything on it is drawn bigger instead.
    public void SetTextScale(double scale) =>
        _canvas.LayoutTransform = scale == 1 ? null : new System.Windows.Media.ScaleTransform(1 / scale, 1 / scale);

    private void Select(QuestTask? quest)
    {
        _selected = quest;
        _way = new();
        if (quest is not null)
        {
            var before = _tree.Links.ToLookup(l => l.To.Quest, l => l.From.Quest);
            var toCheck = new Queue<QuestTask>(new[] { quest });
            while (toCheck.TryDequeue(out var next))
            {
                if (_way.Add(next))
                {
                    before[next].ToList().ForEach(toCheck.Enqueue);
                }
            }
        }
        Selected?.Invoke(this, quest);
        _canvas.InvalidateVisual();
    }

    private static SKRect BoxOf(QuestTreeNode node) =>
        SKRect.Create(Margins + node.Column * ColumnWidth, Margins + (float)node.Row * RowHeight, BoxWidth, BoxHeight);

    // Everything if it can still be read then, or else the part that matters.
    private void PlaceView()
    {
        _isPlaced = true;
        var width = Margins * 2 + (_tree.Columns - 1) * ColumnWidth + BoxWidth;
        var height = Margins * 2 + ((float)_tree.Rows - 1) * RowHeight + BoxHeight;
        _scale = Math.Clamp(Math.Min((float)ActualWidth / width, (float)ActualHeight / height), 0.95f, 1.15f);
        // On the way to a quest it starts at what to do next, not at the far end.
        var focus = _tree.Nodes
            .Where(n => _selected is null ? _stateOf(n.Quest) is QuestState.Active or QuestState.CanStart : _stateOf(n.Quest) != QuestState.Finished)
            .OrderBy(n => _stateOf(n.Quest) switch { QuestState.Active => 0, QuestState.CanStart => 1, _ => 2 })
            .ThenBy(n => _selected is null ? 0 : n.Column)
            .ThenBy(n => n.Row)
            .FirstOrDefault();
        var center = focus is null ? new SKPoint(0, 0) : new SKPoint(BoxOf(focus).MidX, BoxOf(focus).MidY);
        _offset = new SKPoint((float)ActualWidth / 2 - center.X * _scale, (float)ActualHeight / 2 - center.Y * _scale);
        KeepInView();
    }

    // Can't be dragged further than its edges.
    private void KeepInView()
    {
        _offset = new SKPoint(
            Keep(_offset.X, (float)ActualWidth, Margins * 2 + (_tree.Columns - 1) * ColumnWidth + BoxWidth),
            Keep(_offset.Y, (float)ActualHeight, Margins * 2 + ((float)_tree.Rows - 1) * RowHeight + BoxHeight));

        float Keep(float offset, float room, float size) => size * _scale <= room ? 0 : Math.Clamp(offset, room - size * _scale, 0);
    }

    private void OnPaintSurface(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(MapScene.Background);
        if (_tree.Nodes.Count == 0 || ActualWidth <= 0)
        {
            return;
        }
        if (!_isPlaced)
        {
            PlaceView();
        }

        canvas.Scale((float)(e.Info.Width / ActualWidth));
        canvas.Translate(_offset);
        canvas.Scale(_scale);
        var visible = SKRect.Create(-_offset.X / _scale, -_offset.Y / _scale, (float)ActualWidth / _scale, (float)ActualHeight / _scale);

        // The way to the selected quest goes on top of the other lines.
        using var line = new SKPaint { Color = LineColor, IsAntialias = true, IsStroke = true, StrokeWidth = 1.5f };
        using var way = new SKPaint { Color = ColorOf(QuestState.Active), IsAntialias = true, IsStroke = true, StrokeWidth = 2.5f };
        foreach (var (from, to) in _tree.Links.OrderBy(l => _way.Contains(l.To.Quest)))
        {
            var (start, end) = (BoxOf(from), BoxOf(to));
            if (!visible.IntersectsWith(SKRect.Union(start, end)))
            {
                continue;
            }

            // Bends in the last gap, so it goes behind the boxes in between.
            var bend = end.Left - (ColumnWidth - BoxWidth) / 2;
            var builder = new SKPathBuilder();
            builder.MoveTo(start.Right, start.MidY);
            builder.LineTo(end.Left - (ColumnWidth - BoxWidth), start.MidY);
            builder.CubicTo(bend, start.MidY, bend, end.MidY, end.Left - 6, end.MidY);
            builder.LineTo(end.Left, end.MidY);
            using var path = builder.Detach();
            canvas.DrawPath(path, _way.Contains(to.Quest) ? way : line);
        }

        using var nameFont = new SKFont(BodyFace, 13) { Embolden = true };
        using var noteFont = new SKFont(BodyFace, 11.5f);
        foreach (var node in _tree.Nodes)
        {
            var box = BoxOf(node);
            if (visible.IntersectsWith(box))
            {
                DrawBox(canvas, node.Quest, box, nameFont, noteFont);
            }
        }
    }

    private void DrawBox(SKCanvas canvas, QuestTask quest, SKRect box, SKFont nameFont, SKFont noteFont)
    {
        var state = _stateOf(quest);
        var color = ColorOf(state);
        using var fill = new SKPaint { Color = BoxColor, IsAntialias = true };
        using var bar = new SKPaint { Color = color, IsAntialias = true };
        using var edge = new SKPaint
        {
            Color = quest == _selected ? SKColors.White : _way.Contains(quest) ? ColorOf(QuestState.Active) : color.WithAlpha(150),
            IsAntialias = true, IsStroke = true, StrokeWidth = quest == _selected ? 2 : 1,
        };
        canvas.DrawRoundRect(box, 4, 4, fill);
        canvas.DrawRect(SKRect.Create(box.Left, box.Top + 4, 3, box.Height - 8), bar);
        canvas.DrawRoundRect(box, 4, 4, edge);

        using var name = new SKPaint { Color = state is QuestState.Finished or QuestState.Locked ? DimColor : TextColor, IsAntialias = true };
        using var note = new SKPaint { Color = state == QuestState.Locked ? DimColor.WithAlpha(190) : color, IsAntialias = true };
        canvas.DrawText(Shorten(quest.Name, nameFont, box.Width - 24), box.Left + 13, box.Top + 19, SKTextAlign.Left, nameFont, name);
        canvas.DrawText(Shorten(_describe(quest), noteFont, box.Width - 24), box.Left + 13, box.Top + 36, SKTextAlign.Left, noteFont, note);
    }

    private static string Shorten(string text, SKFont font, float width)
    {
        if (font.MeasureText(text) <= width)
        {
            return text;
        }

        while (text.Length > 1 && font.MeasureText(text + "...") > width)
        {
            text = text[..^1];
        }
        return text.TrimEnd() + "...";
    }

    private QuestTask? QuestAt(System.Windows.Point point)
    {
        var place = new SKPoint(((float)point.X - _offset.X) / _scale, ((float)point.Y - _offset.Y) / _scale);
        return _tree.Nodes.Find(n => BoxOf(n).Contains(place))?.Quest;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        var mouse = e.GetPosition(this);
        var scale = Math.Clamp(_scale * MathF.Pow(1.2f, e.Delta / 120f), 0.3f, 1.6f);
        _offset = new SKPoint(
            (float)mouse.X - ((float)mouse.X - _offset.X) / _scale * scale,
            (float)mouse.Y - ((float)mouse.Y - _offset.Y) / _scale * scale);
        _scale = scale;
        KeepInView();
        _canvas.InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && QuestAt(e.GetPosition(this)) is { } quest)
        {
            Opened?.Invoke(this, quest);
            return;
        }

        _dragStart = _dragLast = e.GetPosition(this);
        _isDragging = false;
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var mouse = e.GetPosition(this);
        if (_dragStart is not { } start || (!_isDragging && (mouse - start).Length < 4))
        {
            return;
        }

        _isDragging = true;
        _offset += new SKPoint((float)(mouse.X - _dragLast.X), (float)(mouse.Y - _dragLast.Y));
        _dragLast = mouse;
        KeepInView();
        _canvas.InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        ReleaseMouseCapture();
        if (_dragStart is not null && !_isDragging)
        {
            Select(QuestAt(e.GetPosition(this)));
        }
        _dragStart = null;
    }

    protected override void OnRenderSizeChanged(System.Windows.SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (_isPlaced)
        {
            KeepInView();
        }
        _canvas.InvalidateVisual();
    }
}
