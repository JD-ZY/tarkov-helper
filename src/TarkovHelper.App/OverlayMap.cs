using System.Windows;
using System.Windows.Controls;
using SkiaSharp;
using SkiaSharp.Views.Desktop;
using SkiaSharp.Views.WPF;
using TarkovHelper.Core;

namespace TarkovHelper.App;

// The small map in the corner of the game, centred on the player.
public sealed class OverlayMap : OverlayWindow
{
    private readonly MapView _map;
    private readonly DisplaySettings _display;
    private readonly SKElement _canvas = new();
    private readonly Border _frame;
    private readonly TextBlock _text = new() { Margin = new Thickness(8, 5, 8, 6), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _questText = new() { Margin = new Thickness(8, 0, 8, 1), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _stepText = new() { Margin = new Thickness(8, 0, 8, 7), TextWrapping = TextWrapping.Wrap, FontSize = 12 };

    public OverlayMap(MapView map, DisplaySettings display)
    {
        _map = map;
        _display = display;
        _canvas.PaintSurface += OnPaintSurface;

        var stack = new StackPanel();
        stack.Children.Add(_canvas);
        stack.Children.Add(_text);
        stack.Children.Add(_questText);
        stack.Children.Add(_stepText);
        _text.Foreground = ExtractRow.ToBrush(MapScene.PmcColor);
        _questText.Foreground = ExtractRow.ToBrush(MapScene.QuestColor);
        _frame = new Border { Child = stack, BorderThickness = new Thickness(1) };
        _frame.SetResourceReference(Border.BackgroundProperty, "WindowBrush");
        _frame.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        Content = _frame;
    }

    public void ShowOver(Int32Rect? game)
    {
        _canvas.Width = _canvas.Height = _display.OverlaySize;
        _text.Width = _questText.Width = _stepText.Width = _display.OverlaySize - 16;
        _text.Text = _map.NearestExtract is { } extract ? $"{extract.Name}  {extract.Distance}" : "Take a screenshot in a raid";
        var quest = _map.NearestQuestStep;
        _questText.Text = quest is { } step ? $"{step.Quest}  {step.Distance}" : string.Empty;
        _stepText.Text = quest?.Step ?? string.Empty;
        _questText.Visibility = _stepText.Visibility = quest is null ? Visibility.Collapsed : Visibility.Visible;
        _frame.Opacity = _display.OverlayOpacity;
        ShowOver(game, (area, size) =>
        {
            const int margin = 14;
            var x = _display.OverlayPlace == OverlayPlace.Right ? area.X + area.Width - size.Width - margin : area.X + margin;
            var y = _display.OverlayPlace switch
            {
                OverlayPlace.TopLeft => area.Y + margin,

                // Leaves room for the game's own health and stamina.
                OverlayPlace.BottomLeft => area.Y + area.Height - size.Height - area.Height * 0.14,
                _ => area.Y + (area.Height - size.Height) / 2,
            };
            return new System.Windows.Point(x, y);
        });
        Redraw();
    }

    public void Redraw()
    {
        if (IsVisible)
        {
            _canvas.InvalidateVisual();
        }
    }

    private void OnPaintSurface(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(MapScene.Background);
        var scene = _map.Scene;
        if (scene.Picture is not { } picture || _canvas.ActualWidth <= 0)
        {
            return;
        }

        canvas.Scale((float)(e.Info.Width / _canvas.ActualWidth));
        var size = (float)_canvas.ActualWidth;
        var center = scene.Player is { } player ? scene.ToMap(player.X, player.Z) : new SKPoint(picture.Width / 2, picture.Height / 2);
        scene.Draw(canvas, new MapViewport(size, size, size / (float)_display.OverlayRange / scene.UnitsPerMetre, center), isSmall: true);
    }
}
