using System.Windows;
using System.Windows.Threading;
using SkiaSharp;
using TarkovHelper.Core;
using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;
using TarkovHelper.Core.Position;

namespace TarkovHelper.App;

// The raid timer, and the dangers on the map: mines, snipers and bosses.
public partial class MapWindow
{
    private static readonly SKColor MineColor = new(0xff, 0x30, 0x30);
    private static readonly SKColor SniperColor = new(0xff, 0xa0, 0x20);
    private static readonly SKColor BossColor = new(0xd0, 0x80, 0xff);

    private readonly DispatcherTimer _raidTimer = new() { Interval = TimeSpan.FromSeconds(5) };

    private Dictionary<string, MapDetails>? _mapDetails;
    private GameMode _mapDetailsMode;

    // The map being played, by its variant name ("night-factory"), or null if
    // the game hasn't loaded one since this app started.
    private string? _raidMapName;
    private RaidClock? _raidClock;

    private void SetUpRaidInfo()
    {
        MineKeyRun.Foreground = ExtractRow.ToBrush(MineColor);
        SniperKeyRun.Foreground = ExtractRow.ToBrush(SniperColor);
        BossKeyRun.Foreground = ExtractRow.ToBrush(BossColor);

        _raidTimer.Tick += (_, _) =>
        {
            ShowRaidTime();
            ShowSpawnsForRaid(AreSpawnsFresh);
        };
        Closed += (_, _) => _raidTimer.Stop();
    }

    private async Task LoadMapDetailsAsync(GameMode mode)
    {
        _mapDetailsMode = mode;
        Dictionary<string, MapDetails>? details;
        try
        {
            details = await _mapDetailsRepository.LoadAsync(mode);
        }
        catch (Exception)
        {
            // Like extracts and loot, the map is still useful without these.
            details = null;
        }

        // The player may have switched mode while this was loading.
        if (mode == _mapDetailsMode)
        {
            _mapDetails = details;
            UpdateDangers();
            ShowRaidTime();
            UpdateSpawns();
            UpdateRoute();
        }
    }

    // clock is null outside a raid.
    public void SetRaid(string? mapVariantName, RaidClock? clock)
    {
        // Show what this player can use: a Scav can't take PMC extracts.
        if (clock is not null && clock != _raidClock)
        {
            ExtractFactionComboBox.SelectedIndex = clock.IsScav ? 2 : 1;
        }

        _raidMapName = mapVariantName;
        _raidClock = clock;
        _raidTimer.IsEnabled = clock is not null;
        ShowRaidTime();
        ShowSpawnsForRaid(AreSpawnsFresh);
        UpdateCurrentExtracts();
    }

    // The last screenshot of one raid says nothing about the next, and other
    // extracts may be open.
    public void ForgetPosition()
    {
        _highlightedExtract = null;
        _lastPosition = null;
        _firstSeen = null;
    }

    // Null if another map is being looked at. When the raid's map isn't known
    // (this app was opened partway through it), the player picks it by hand.
    private PlayerPosition? PositionOnShownMap => IsShowingAnotherMap ? null : _lastPosition;

    private bool IsShowingAnotherMap => _raidMapName is not null && MapNames.BaseName(_raidMapName) != _currentMapName;

    private void ShowRaidTime()
    {
        var minutes = _raidMapName is not null ? _mapDetails?.GetValueOrDefault(_raidMapName)?.RaidMinutes ?? 0 : 0;
        RaidTimeText.Text = _raidClock is not null && minutes > 0 ? _raidClock.Describe(minutes, DateTime.Now) : string.Empty;
        RaidTimeText.Visibility = RaidTimeText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        RaidTimeText.Foreground = _raidClock?.TimeLeft(minutes, DateTime.Now) < TimeSpan.FromMinutes(10)
            ? System.Windows.Media.Brushes.Orange
            : System.Windows.Media.Brushes.White;
    }

    // Which map's details go with the one on screen: the raid's own variant if
    // that's what is shown.
    private string? ShownDetailsName =>
        _raidMapName is not null && !IsShowingAnotherMap ? _raidMapName : _currentMapName;

    private MapDetails? ShownDetails => ShownDetailsName is { } name ? _mapDetails?.GetValueOrDefault(name) : null;

    private void OnShowDangersChanged(object sender, RoutedEventArgs e)
    {
        // Also raised while the window is being built.
        if (IsLoaded)
        {
            UpdateDangers();
            MapCanvas.InvalidateVisual();
        }
    }

    private void UpdateDangers()
    {
        var details = ShowDangersCheckBox.IsChecked == true ? ShownDetails : null;
        BossHeaderText.Text = details is null ? string.Empty
            : details.Bosses.Count == 0 ? $"No bosses on {MapNames.Display(ShownDetailsName!)}"
            : $"Bosses on {MapNames.Display(ShownDetailsName!)}";
        BossList.ItemsSource = details?.Bosses.Select(DescribeBoss).ToList();
        SeasonChancesText.Visibility = _mapDetailsMode == GameMode.PvpSeason && details?.Bosses.Count > 0
            ? Visibility.Visible
            : Visibility.Collapsed;
        BossPanel.Visibility = details is null ? Visibility.Collapsed : Visibility.Visible;
        MineKeyRun.Text = details?.Hazards.Any(h => h.Type != "sniper") == true
            ? details.Hazards.Any(h => h.Type == "minefield") ? "Red: mines. " : "Red: traps. "
            : string.Empty;
        SniperKeyRun.Text = details?.Hazards.Any(h => h.Type == "sniper") == true ? "Orange: snipers. " : string.Empty;
        BossKeyRun.Text = details?.Bosses.Any(b => b.Locations.Count > 0) == true ? "Purple: where bosses can appear." : string.Empty;
    }

    private static string DescribeBoss(BossSpawn boss) =>
        $"{boss.Name}: {Percent(boss.Chance)}" +
        (boss.IsTriggered ? " if something sets them off" : string.Empty) +
        (boss.Locations.Count == 0 ? ", anywhere" : string.Empty) +
        (boss.FromMinutes >= 5 ? $", from {boss.FromMinutes} min in" : string.Empty);

    private static string Percent(double chance) => $"{Math.Round(chance * 100)}%";

    private void DrawHazards(
        SKCanvas canvas, MapCalibration calibration, float imageWidth, float imageHeight, float scale, float offsetX, float offsetY)
    {
        canvas.Save();

        // Most of these line the edge of the map and stick out past the image.
        canvas.ClipRect(SKRect.Create(offsetX, offsetY, imageWidth * scale, imageHeight * scale));

        foreach (var hazard in ShownDetails?.Hazards ?? new())
        {
            var color = hazard.Type == "sniper" ? SniperColor : MineColor;
            using var fillPaint = new SKPaint { Color = color.WithAlpha(70), IsAntialias = true, Style = SKPaintStyle.Fill };
            using var strokePaint = new SKPaint { Color = color.WithAlpha(170), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1 };

            var pathBuilder = new SKPathBuilder();
            for (var i = 0; i < hazard.Outline.Count; i++)
            {
                var point = ToCanvas(hazard.Outline[i]);
                if (i == 0)
                {
                    pathBuilder.MoveTo(point.X, point.Y);
                }
                else
                {
                    pathBuilder.LineTo(point.X, point.Y);
                }
            }
            pathBuilder.Close();
            using var path = pathBuilder.Detach();
            canvas.DrawPath(path, fillPaint);
            canvas.DrawPath(path, strokePaint);
        }

        canvas.Restore();

        SKPoint ToCanvas(MapPoint point)
        {
            var (x, y) = MapCoordinateTransform.WorldToSvgPixel(point.X, point.Z, calibration, imageWidth, imageHeight);
            return new SKPoint(x * scale + offsetX, y * scale + offsetY);
        }
    }

    // One circle per area, around every spot a boss can appear in, naming all
    // the bosses that use it.
    private void DrawBosses(
        SKCanvas canvas, MapCalibration calibration, float imageWidth, float imageHeight, float scale, float offsetX, float offsetY)
    {
        using var fillPaint = new SKPaint { Color = BossColor.WithAlpha(45), IsAntialias = true, Style = SKPaintStyle.Fill };
        using var strokePaint = new SKPaint { Color = BossColor, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f };
        using var font = new SKFont { Size = 12 };
        using var textOutlinePaint = new SKPaint
        {
            Color = new SKColor(0, 0, 0, 220),
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2.5f,
        };
        using var textFillPaint = new SKPaint { Color = BossColor, IsAntialias = true };

        var areas = (ShownDetails?.Bosses ?? new())
            .SelectMany(b => b.Locations.Select(l => (Boss: b, Location: l)))
            .GroupBy(x => x.Location.Zone);

        foreach (var area in areas)
        {
            var spots = area.SelectMany(x => x.Location.Positions)
                .Select(p => MapCoordinateTransform.WorldToSvgPixel(p.X, p.Z, calibration, imageWidth, imageHeight))
                .Select(p => new SKPoint(p.PixelX * scale + offsetX, p.PixelY * scale + offsetY))
                .ToList();
            var center = new SKPoint(
                (spots.Min(p => p.X) + spots.Max(p => p.X)) / 2,
                (spots.Min(p => p.Y) + spots.Max(p => p.Y)) / 2);
            var radius = Math.Max(10, spots.Max(p => SKPoint.Distance(p, center)) + 4);

            canvas.DrawCircle(center, radius, fillPaint);
            canvas.DrawCircle(center, radius, strokePaint);

            var y = center.Y - radius - 4;
            foreach (var (boss, location) in area.OrderBy(x => x.Location.Chance))
            {
                var text = $"{boss.Name} {Percent(location.Chance)}";
                canvas.DrawText(text, center.X, y, SKTextAlign.Center, font, textOutlinePaint);
                canvas.DrawText(text, center.X, y, SKTextAlign.Center, font, textFillPaint);
                y -= 13;
            }
        }
    }
}
