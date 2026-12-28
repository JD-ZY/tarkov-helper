using System.Windows;
using System.Windows.Controls;
using SkiaSharp;
using TarkovHelper.Core;
using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;
using TarkovHelper.Core.Position;

namespace TarkovHelper.App;

// The quest route, and where other PMCs may have started.
public partial class MapWindow
{
    private static readonly SKColor RouteColor = new(0xff, 0xff, 0xff);
    private static readonly SKColor SpawnColor = new(0x4d, 0xa6, 0xff);

    // Where someone started stops mattering once they've had time to move.
    private static readonly TimeSpan SpawnsMatterFor = TimeSpan.FromMinutes(5);

    private IReadOnlyCollection<QuestTask> _quests = Array.Empty<QuestTask>();
    private IReadOnlySet<string> _carried = new HashSet<string>();
    private QuestRoute _route = new();

    // Where the player was first seen this raid.
    private MapPoint? _firstSeen;
    private bool _areSpawnsShownForRaid;

    // The player ticked a step in the route, or something they have on them.
    public event EventHandler<(QuestTask Task, TaskObjective Objective)>? StepDone;
    public event EventHandler<(string NeedId, bool IsCarried)>? CarriedChanged;

    public void SetQuests(IReadOnlyCollection<QuestTask> quests, IReadOnlySet<string> carried)
    {
        _quests = quests;
        _carried = carried;
        UpdateRoute();
    }

    private static MapPoint ToPoint(PlayerPosition position) => new() { X = position.X, Z = position.Z };

    private void UpdateRoute()
    {
        RoutePanel.Children.Clear();
        _route = new QuestRoute();
        if (_currentMapName is null)
        {
            AddRouteText("Pick a map to see a route for its quests.");
        }
        else if (_raidClock?.IsScav == true && !IsShowingAnotherMap)
        {
            AddRouteText("You're a Scav this raid. Quests only count on your PMC.");
        }
        else
        {
            // An extract picked in the list is where the player wants to end.
            var extracts = _highlightedExtract is { } picked
                ? new List<MapExtract> { picked }
                : QuestRoutePlanner.OrdinaryPmcExtracts(_extractsByMap?.GetValueOrDefault(_currentMapName) ?? new());
            var position = PositionOnShownMap;
            _route = QuestRoutePlanner.Build(
                _quests, _currentMapName, _carried, position is { } player ? ToPoint(player) : null,
                extracts, ShownDetails?.Hazards ?? new());
            ShowRoute(position);
        }

        MapCanvas.InvalidateVisual();
    }

    private void ShowRoute(PlayerPosition? position)
    {
        if (_route.Stops.Count == 0)
        {
            AddRouteText(_route.Needs.Count > 0
                ? "Nothing you can do yet. Tick what you have on you below."
                : "None of your active quests has a place to go to on this map.");
        }
        else
        {
            AddRouteText(position is null
                ? "Take a screenshot in game to start the route from where you are. Tick steps as you do them."
                : $"About {_route.TotalMetres:N0} m in straight lines. Tick steps as you do them.");
        }

        for (var i = 0; i < _route.Stops.Count; i++)
        {
            var stop = _route.Stops[i];
            var where = i == 0 && position is { } from ? DescribeFrom(from, stop.Place)
                : i == 0 ? "start here"
                : $"{stop.Metres} m on";
            AddRouteHeading($"{i + 1}.  {where}{MineWarning(stop.HasMines)}");
            foreach (var step in stop.Steps)
            {
                var places = step.PlaceCount == 1 ? string.Empty
                    : step.Objective.Type == "findQuestItem" ? $" (it can be in {step.PlaceCount} places; this is one)"
                    : $" (any of {step.PlaceCount} places will do)";
                var box = AddRouteCheckBox($"{step.Task.Name}: {RaidPlanner.DescribeObjective(step.Objective)}{places}", false);
                box.IsEnabled = step.Task.Id is not null && step.Objective.Id is not null;
                box.Click += (_, _) => StepDone?.Invoke(this, (step.Task, step.Objective));
            }
        }

        if (_route.Extract is { } extract)
        {
            AddRouteHeading($"Leave: {extract.Name}, {_route.ExtractMetres} m on{MineWarning(_route.HasMinesToExtract)}");
            AddRouteText(extract == _highlightedExtract
                ? "You picked this one in the other tab."
                : "The handiest one, but it may not be open to you. To end somewhere else, click an extract in the other tab.");
        }

        if (_route.Needs.Count > 0)
        {
            AddRouteHeading("Tick what you have on you");
            AddRouteText("Steps you're missing something for are left out. Keys stay ticked after a raid, items don't.");
            foreach (var need in _route.Needs.OrderByDescending(n => n.IsKey).ThenBy(n => n.Text))
            {
                var box = AddRouteCheckBox(need.Text, need.IsCarried);
                box.Click += (_, _) => CarriedChanged?.Invoke(this, (need.Id, box.IsChecked == true));
            }
        }

        AddRouteSection("Not possible yet", _route.NotYet);
        AddRouteSection("Also here, with no set place", _route.NoSetPlace);
    }

    private static string DescribeFrom(PlayerPosition player, MapPoint place)
    {
        var from = RelativePosition.Of(place.X, place.Z, player);
        return $"{from.Arrow} {from.Metres} m, {from.Direction}";
    }

    private static string MineWarning(bool hasMines) => hasMines ? " (go round the mines)" : string.Empty;

    private void AddRouteSection(string heading, List<string> lines)
    {
        if (lines.Count > 0)
        {
            AddRouteHeading(heading);
            lines.ForEach(l => AddRouteText($"•  {l}"));
        }
    }

    private void AddRouteText(string text) =>
        RoutePanel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1) });

    private void AddRouteHeading(string text) =>
        RoutePanel.Children.Add(new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            FontWeight = FontWeights.Bold,
            Foreground = System.Windows.Media.Brushes.White,
            Margin = new Thickness(0, 10, 0, 2),
        });

    private System.Windows.Controls.CheckBox AddRouteCheckBox(string text, bool isChecked)
    {
        var box = new System.Windows.Controls.CheckBox
        {
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
            Foreground = System.Windows.Media.Brushes.LightGray,
            IsChecked = isChecked,
            Margin = new Thickness(0, 2, 0, 2),
        };
        RoutePanel.Children.Add(box);
        return box;
    }

    private void OnShowRouteChanged(object sender, RoutedEventArgs e) => MapCanvas.InvalidateVisual();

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

    private void DrawRoute(
        SKCanvas canvas, MapCalibration calibration, float imageWidth, float imageHeight, float scale, float offsetX, float offsetY)
    {
        if (_route.Stops.Count == 0)
        {
            return;
        }

        using var dash = SKPathEffect.CreateDash(new[] { 8f, 5f }, 0);
        using var linePaint = new SKPaint
        {
            Color = RouteColor, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.5f, PathEffect = dash,
        };
        using var minePaint = new SKPaint
        {
            Color = MineColor, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.5f, PathEffect = dash,
        };

        SKPoint? previous = PositionOnShownMap is { } position ? ToCanvas(ToPoint(position)) : null;
        foreach (var stop in _route.Stops)
        {
            DrawLeg(ToCanvas(stop.Place), stop.HasMines);
        }
        if (_route.Extract is { } extract)
        {
            DrawLeg(ToCanvas(new MapPoint { X = extract.X, Z = extract.Z }), _route.HasMinesToExtract);
        }

        using var circlePaint = new SKPaint { Color = RouteColor, IsAntialias = true, Style = SKPaintStyle.Fill };
        using var circleEdgePaint = new SKPaint { Color = SKColors.Black, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f };
        using var numberPaint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        using var font = new SKFont(SKTypeface.FromFamilyName(null, SKFontStyle.Bold), 13);
        for (var i = 0; i < _route.Stops.Count; i++)
        {
            var center = ToCanvas(_route.Stops[i].Place);
            canvas.DrawCircle(center, 10, circlePaint);
            canvas.DrawCircle(center, 10, circleEdgePaint);
            canvas.DrawText($"{i + 1}", center.X, center.Y + 4.5f, SKTextAlign.Center, font, numberPaint);
        }

        void DrawLeg(SKPoint to, bool hasMines)
        {
            if (previous is { } from)
            {
                canvas.DrawLine(from, to, hasMines ? minePaint : linePaint);
            }
            previous = to;
        }

        SKPoint ToCanvas(MapPoint point)
        {
            var (x, y) = MapCoordinateTransform.WorldToSvgPixel(point.X, point.Z, calibration, imageWidth, imageHeight);
            return new SKPoint(x * scale + offsetX, y * scale + offsetY);
        }
    }
}
