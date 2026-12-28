using System.Windows;
using SkiaSharp;
using TarkovHelper.Core;
using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;
using TarkovHelper.Core.Position;

namespace TarkovHelper.App;

// Where other PMCs may have started.
public partial class MapWindow
{
    private static readonly SKColor SpawnColor = new(0x4d, 0xa6, 0xff);

    // Where someone started stops mattering once they've had time to move.
    private static readonly TimeSpan SpawnsMatterFor = TimeSpan.FromMinutes(5);

    // Where the player was first seen this raid.
    private MapPoint? _firstSeen;
    private bool _areSpawnsShownForRaid;

    private static MapPoint ToPoint(PlayerPosition position) => new() { X = position.X, Z = position.Z };

    private static string DescribeFrom(PlayerPosition player, MapPoint place)
    {
        var from = RelativePosition.Of(place.X, place.Z, player);
        return $"{from.Arrow} {from.Metres} m, {from.Direction}";
    }

    // Turned on by itself at the start of a PMC raid and off again when it's
    // old news, unless the player has set it by hand since.
    private void ShowSpawnsForRaid(bool show)
    {
        if (show != _areSpawnsShownForRaid)
        {
            _areSpawnsShownForRaid = show;
            ShowSpawnsCheckBox.IsChecked = show;
            UpdateSpawns();
        }
    }

    // In PvE the other PMCs are bots, which don't use these.
    private bool AreSpawnsFresh =>
        _raidClock is { IsScav: false } clock && _mapDetailsMode != GameMode.Pve && DateTime.Now - clock.StartedAt < SpawnsMatterFor;

    private void OnShowSpawnsClick(object sender, RoutedEventArgs e) => UpdateSpawns();

    // Every spawn but the player's own, nearest first when their position is known.
    private List<MapPoint> OtherSpawns()
    {
        var spawns = ShownDetails?.PmcSpawns ?? new();
        var own = _firstSeen is not null && !IsShowingAnotherMap ? PmcSpawns.FindOwn(spawns, _firstSeen) : null;
        var others = spawns.Where(s => s != own);
        return PositionOnShownMap is { } position ? others.OrderBy(s => PmcSpawns.Distance(s, ToPoint(position))).ToList() : others.ToList();
    }

    private void UpdateSpawns()
    {
        var nearest = PositionOnShownMap is { } position && AreSpawnsFresh
            ? OtherSpawns().Take(3).Select(s => DescribeFrom(position, s)).ToList()
            : new();
        SpawnText.Text = nearest.Count == 0 ? string.Empty
            : $"PMCs may have started (blue squares): {string.Join("; ", nearest)}. " +
              $"The map has {ShownDetails!.PmcSpawns.Count} starting areas for {ShownDetails.Players} PMCs.";
        SpawnText.Visibility = nearest.Count > 0 && ShowSpawnsCheckBox.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        MapCanvas.InvalidateVisual();
    }

    private void DrawSpawns(
        SKCanvas canvas, MapCalibration calibration, float imageWidth, float imageHeight, float scale, float offsetX, float offsetY)
    {
        using var fillPaint = new SKPaint { Color = SpawnColor, IsAntialias = true, Style = SKPaintStyle.Fill };
        using var strokePaint = new SKPaint { Color = SKColors.Black, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1 };
        using var nearPaint = new SKPaint { Color = SpawnColor, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2 };

        var spawns = OtherSpawns();
        for (var i = 0; i < spawns.Count; i++)
        {
            var (x, y) = MapCoordinateTransform.WorldToSvgPixel(spawns[i].X, spawns[i].Z, calibration, imageWidth, imageHeight);
            var square = SKRect.Create(x * scale + offsetX - 4, y * scale + offsetY - 4, 8, 8);
            canvas.DrawRect(square, fillPaint);
            canvas.DrawRect(square, strokePaint);
            if (i < 3 && PositionOnShownMap is not null)
            {
                square.Inflate(5, 5);
                canvas.DrawRect(square, nearPaint);
            }
        }
    }
}
