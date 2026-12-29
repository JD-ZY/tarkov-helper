using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SkiaSharp;
using SkiaSharp.Views.Desktop;
using TarkovHelper.Core;
using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;
using TarkovHelper.Core.Position;

namespace TarkovHelper.App;

// The live map. This part loads maps and handles moving around on them; the
// other files are about what's on them.
public partial class MapView : UserControl
{
    private sealed record MapOption(string Label, string? NormalizedName);

    private const string FollowRaid = "Follow current raid";

    private readonly MapDataRepository _mapDataRepository;
    private readonly MapImageRepository _images;
    private readonly ExtractRepository _extractRepository;
    private readonly MapDetailsRepository _mapDetailsRepository;
    private readonly LootRepository _lootRepository;
    private readonly DisplaySettings _display;
    private readonly Action _saveSettings;

    private Dictionary<string, MapCalibration>? _calibrations;
    private Dictionary<string, List<MapExtract>>? _extractsByMap;
    private Dictionary<string, List<LootContainerSpawn>>? _lootContainersByMap;

    // Set even when there's no image (and so no calibration) for the map.
    private string? _currentMapName;
    private MapLayer? _floor;

    // Once the player picks a map by hand, it stays until they pick "Follow
    // current raid" or start a raid on another one.
    private bool _isManualMapOverride;

    // Cancelled when another map or floor is wanted, so a slow download can't
    // finish late and put the wrong map on screen.
    private CancellationTokenSource _loading = new();

    private PlayerPosition? _lastPosition;

    // Null shows the whole map, whatever the window's size.
    private MapViewport? _zoomedView;
    private float _screenScale = 1;

    // A sharp picture of the part being looked at, made once it stops moving.
    private readonly DispatcherTimer _detailTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private (SKImage Image, SKRect Area, float Scale)? _detail;
    private int _detailRequest;

    private Point? _dragStart;
    private Point _dragLast;
    private bool _isDragging;

    public MapView(
        MapDataRepository mapDataRepository, MapImageRepository images, ExtractRepository extractRepository,
        MapDetailsRepository mapDetailsRepository, LootRepository lootRepository, DisplaySettings display, Action saveSettings)
    {
        _mapDataRepository = mapDataRepository;
        _images = images;
        _extractRepository = extractRepository;
        _mapDetailsRepository = mapDetailsRepository;
        _lootRepository = lootRepository;
        _display = display;
        _saveSettings = saveSettings;
        InitializeComponent();
        SetUpLayers();
        SetUpRaidInfo();
        _detailTimer.Tick += async (_, _) => await DrawDetailAsync();
        ShowStatus("Loading maps...");
        _ = LoadDataAsync();
    }

    public MapScene Scene { get; } = new();
    public string? CurrentMapName => _currentMapName;

    // Something on the map changed, for the small map on top of the game.
    public event EventHandler? SceneChanged;

    // The player clicked something about an item, e.g. a locked door.
    public event EventHandler<string>? ItemRequested;

    public event EventHandler? PopOutRequested;

    // Loading

    private async Task LoadDataAsync()
    {
        // Side by side: the map is still useful without loot.
        await Task.WhenAll(LoadCalibrationsAsync(), LoadLootAsync());
    }

    private async Task LoadCalibrationsAsync()
    {
        try
        {
            _calibrations = await _mapDataRepository.LoadCalibrationsAsync();
            PopulateMapSelector();
            if (_currentMapName is null)
            {
                ShowStatus("Pick a map, or start a raid and it will show up here.");
            }
            else
            {
                await LoadPictureAsync();
            }
        }
        catch (Exception ex)
        {
            AppLog.Write("Loading the map list", ex);
            ShowStatus("Couldn't load the maps. Check your internet connection, then press Refresh in Settings.");
        }
    }

    private async Task LoadExtractsAsync(GameMode mode)
    {
        try
        {
            var extracts = await _extractRepository.LoadExtractsAsync(mode);

            // The player may have switched mode while this was loading.
            if (mode != _gameMode)
            {
                return;
            }

            _extractsByMap = extracts;

            // Maps without an image can still show their extracts.
            PopulateMapSelector();
            UpdateCurrentExtracts();
        }
        catch (Exception ex)
        {
            AppLog.Write("Loading extracts", ex);
            ExtractListStatusText.Text = "Couldn't load the extract list.";
        }
    }

    private async Task LoadLootAsync()
    {
        try
        {
            _lootContainersByMap = await _lootRepository.LoadAsync();
            UpdateMarkers();
        }
        catch (Exception ex)
        {
            AppLog.Write("Loading loot containers", ex);
        }
    }

    // After the player asked for fresh data, or to try again after a failure.
    public async Task ReloadAsync()
    {
        await LoadDataAsync();
        await Task.WhenAll(LoadExtractsAsync(_gameMode), LoadMapDetailsAsync(_gameMode));
    }

    private void PopulateMapSelector()
    {
        if (_calibrations is null)
        {
            return;
        }

        var options = new List<MapOption> { new(FollowRaid, null) };
        options.AddRange(_calibrations.Keys
            .Union((_extractsByMap ?? new()).Where(m => m.Value.Count > 0).Select(m => MapNames.BaseName(m.Key)))
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .Select(name => new MapOption(
                MapNames.Display(name) + _questCounts.GetValueOrDefault(name) switch { 0 => "", 1 => " (1 quest)", var n => $" ({n} quests)" }, name)));

        MapSelector.SelectionChanged -= OnMapSelectorChanged;
        MapSelector.ItemsSource = options;
        MapSelector.SelectionChanged += OnMapSelectorChanged;
        SyncMapSelector();
    }

    // The box shows what's going on even when the map was changed by a raid.
    private void SyncMapSelector()
    {
        if (MapSelector.ItemsSource is not List<MapOption> options)
        {
            return;
        }

        var wanted = _isManualMapOverride ? _currentMapName : null;
        MapSelector.SelectionChanged -= OnMapSelectorChanged;
        options[0] = new MapOption(RaidMapName is { } raidMap ? $"Current raid: {MapNames.Display(raidMap)}" : FollowRaid, null);
        MapSelector.Items.Refresh();
        MapSelector.SelectedItem = options.Find(o => o.NormalizedName == wanted) ?? options[0];
        MapSelector.SelectionChanged += OnMapSelectorChanged;
    }

    private void OnMapSelectorChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MapSelector.SelectedItem is not MapOption option)
        {
            return;
        }

        _isManualMapOverride = option.NormalizedName is not null;
        if ((option.NormalizedName ?? RaidMapName) is { } map)
        {
            _ = ShowMapAsync(map);
        }
    }

    // The player picked a map somewhere else in the app.
    public void PickMap(string normalizedName)
    {
        _isManualMapOverride = true;
        _ = ShowMapAsync(normalizedName);
        SyncMapSelector();
    }

    private async Task ShowMapAsync(string normalizedName)
    {
        if (normalizedName == _currentMapName && Scene.Picture is not null)
        {
            return;
        }

        _currentMapName = normalizedName;
        _floor = null;
        _zoomedView = null;
        SetPin(null);
        ClearPicture();
        UpdateFloors();
        SyncMapSelector();
        UpdateCurrentExtracts();
        if (_calibrations is not null)
        {
            await LoadPictureAsync();
        }
    }

    private MapCalibration? CurrentCalibration => _currentMapName is null ? null : _calibrations?.GetValueOrDefault(_currentMapName);

    // Loads the picture for the current map and floor.
    private async Task LoadPictureAsync()
    {
        _loading.Cancel();
        _loading = new CancellationTokenSource();
        var ct = _loading.Token;

        var name = MapNames.Display(_currentMapName!);
        if (CurrentCalibration is not { } calibration || (calibration.SvgPath ?? calibration.TilePath) is null)
        {
            ClearPicture();
            ShowStatus($"There's no picture of {name} yet. Its extracts, quests and bosses are listed on the right.");
            return;
        }

        UpdateFloors();
        MapProgress.IsIndeterminate = true;
        MapProgress.Visibility = Visibility.Visible;
        if (Scene.Picture is null)
        {
            ShowStatus($"Loading {name}...");
        }

        MapPicture? picture = null;
        string? problem = null;
        try
        {
            picture = await MapPicture.LoadAsync(_images, calibration, _floor, ct);
            problem = picture is null ? $"There's something wrong with the picture of {name}. Try again later." : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or System.Xml.XmlException)
        {
            AppLog.Write($"Loading the picture of {name}", ex);
            problem = $"Couldn't load the picture of {name}. Check your internet connection and pick the map again.";
        }

        if (ct.IsCancellationRequested)
        {
            Release(picture);
            return;
        }

        MapProgress.IsIndeterminate = false;
        MapProgress.Visibility = Visibility.Collapsed;
        ClearPicture();
        ShowStatus(problem);
        if (picture is null)
        {
            return;
        }

        Scene.SetPicture(calibration, picture, _floor);
        CreditText.Text = (calibration.Author is { } author ? $"Map by {author}, from tarkov.dev" : "Map from tarkov.dev") +
            (_floor is not null && !picture.HasFloor ? $"  ·  no drawing of this floor, so this is the ground" : string.Empty);
        UpdateTrail();
        UpdateMarkers();
        QueueDetail();
    }

    private void ShowStatus(string? text)
    {
        MapStatusText.Text = text ?? string.Empty;
        MapStatusText.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ClearPicture()
    {
        var old = Scene.Picture;
        Scene.SetPicture(null, null, null);
        ClearDetail();
        CreditText.Text = string.Empty;
        Release(old);
        Redraw();
    }

    private static void Release(MapPicture? picture)
    {
        if (picture is not null)
        {
            picture.Whole.Dispose();
            _ = Task.Run(picture.Dispose);
        }
    }

    // Floors

    private void UpdateFloors()
    {
        FloorPanel.Children.Clear();
        if (CurrentCalibration is not { Layers.Count: > 0 } calibration)
        {
            return;
        }

        foreach (var floor in calibration.FloorsFromTop())
        {
            var button = new RadioButton
            {
                Content = floor?.Name ?? "Ground",
                Style = (Style)FindResource("ChoiceButton"),
                GroupName = "Floors",
                IsChecked = floor == _floor,
                Margin = new Thickness(0, 0, 0, -1),
                Padding = new Thickness(10, 5, 10, 5),
                FontSize = 12,
            };
            button.Checked += (_, _) => ShowFloor(floor);
            FloorPanel.Children.Add(button);
        }
    }

    private void ShowFloor(MapLayer? floor)
    {
        if (floor != _floor)
        {
            _floor = floor;
            _ = LoadPictureAsync();
        }
    }

    // Moving around

    private MapViewport View
    {
        get
        {
            var width = (float)Math.Max(1, MapCanvas.ActualWidth);
            var height = (float)Math.Max(1, MapCanvas.ActualHeight);
            if (_zoomedView is { } zoomed)
            {
                return zoomed with { Width = width, Height = height };
            }

            return Scene.Picture is { } picture
                ? new MapViewport(width, height, FitScale(picture, width, height), new SKPoint(picture.Width / 2, picture.Height / 2))
                : new MapViewport(width, height, 1, SKPoint.Empty);
        }
    }

    // Leaves an edge, because extracts often sit right on the edge of the map.
    private static float FitScale(MapPicture picture, float width, float height) =>
        Math.Max(Math.Min((width - 56) / picture.Width, (height - 56) / picture.Height), 0.01f);

    // Keeps the spot under the mouse where it is.
    private void Zoom(float factor, SKPoint around)
    {
        if (Scene.Picture is not { } picture)
        {
            return;
        }

        var view = View;
        var fit = FitScale(picture, view.Width, view.Height);
        var closest = Math.Max(fit, 14 / Scene.UnitsPerMetre); // 14 pixels to a metre
        var scale = Math.Clamp(view.Scale * factor, fit, closest);
        if (scale <= fit * 1.01f)
        {
            _zoomedView = null;
        }
        else
        {
            var fixedSpot = view.ToMap(around);
            var center = new SKPoint(
                fixedSpot.X - (around.X - view.Width / 2) / scale,
                fixedSpot.Y - (around.Y - view.Height / 2) / scale);
            SetView(view with { Scale = scale, Center = center });
        }

        HideTip();
        QueueDetail();
        Redraw();
    }

    private void SetView(MapViewport view)
    {
        if (Scene.Picture is { } picture)
        {
            _zoomedView = view with { Center = new SKPoint(Math.Clamp(view.Center.X, 0, picture.Width), Math.Clamp(view.Center.Y, 0, picture.Height)) };
        }
    }

    // Only when zoomed in: the whole map always has the player on it.
    private void CenterOnPlayer()
    {
        if (_display.FollowPlayer && _zoomedView is { } view && Scene.Picture is not null && PositionOnShownMap is { } position)
        {
            SetView(view with { Center = Scene.ToMap(position.X, position.Z) });
            QueueDetail();
        }
    }

    // metres is how much of the map to show from side to side. Does nothing
    // while the map has never been on screen: it has no size yet.
    private void LookAt(MapPoint place, float metres)
    {
        if (Scene.Picture is { } picture && MapCanvas.ActualWidth > 0)
        {
            var view = View;
            var scale = Math.Max(FitScale(picture, view.Width, view.Height), view.Width / metres / Scene.UnitsPerMetre);
            SetView(view with { Scale = Math.Max(scale, _zoomedView?.Scale ?? 0), Center = Scene.ToMap(place.X, place.Z) });
            QueueDetail();
            Redraw();
        }
    }

    private void OnMapWheel(object sender, MouseWheelEventArgs e)
    {
        Zoom(MathF.Pow(1.25f, e.Delta / 120f), ToSkia(e.GetPosition(MapCanvas)));
        e.Handled = true;
    }

    private void OnMapPressed(object sender, MouseButtonEventArgs e)
    {
        Focus();
        _dragStart = _dragLast = e.GetPosition(MapCanvas);
        _isDragging = false;
        MapCanvas.CaptureMouse();
    }

    private void OnMapReleased(object sender, MouseButtonEventArgs e)
    {
        MapCanvas.ReleaseMouseCapture();
        MapCanvas.Cursor = Cursors.Hand;
        if (_dragStart is not null && !_isDragging && Scene.FindMarker(View, ToSkia(e.GetPosition(MapCanvas))) is { } marker)
        {
            OnMarkerClicked(marker);
        }
        _dragStart = null;
    }

    private void OnMapMouseMove(object sender, MouseEventArgs e)
    {
        var mouse = e.GetPosition(MapCanvas);
        if (_dragStart is not { } start)
        {
            ShowTipAt(mouse);
            return;
        }

        // A click with a slightly unsteady hand isn't a drag.
        if (!_isDragging && (mouse - start).Length < 4)
        {
            return;
        }

        _isDragging = true;
        MapCanvas.Cursor = Cursors.SizeAll;
        HideTip();
        if (Scene.Picture is not null)
        {
            var view = View;
            SetView(view with
            {
                Center = new SKPoint(view.Center.X - (float)(mouse.X - _dragLast.X) / view.Scale, view.Center.Y - (float)(mouse.Y - _dragLast.Y) / view.Scale),
            });
            QueueDetail();
            Redraw();
        }
        _dragLast = mouse;
    }

    private void OnMapMouseLeave(object sender, MouseEventArgs e) => HideTip();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.OriginalSource is not MapView)
        {
            return;
        }

        var middle = new SKPoint((float)MapCanvas.ActualWidth / 2, (float)MapCanvas.ActualHeight / 2);
        e.Handled = true;
        switch (e.Key)
        {
            case Key.OemPlus or Key.Add:
                Zoom(1.4f, middle);
                break;
            case Key.OemMinus or Key.Subtract:
                Zoom(1 / 1.4f, middle);
                break;
            case Key.Left:
                Pan(-80, 0);
                break;
            case Key.Right:
                Pan(80, 0);
                break;
            case Key.Up:
                Pan(0, -80);
                break;
            case Key.Down:
                Pan(0, 80);
                break;
            default:
                e.Handled = false;
                break;
        }
    }

    private void Pan(float x, float y)
    {
        var view = View;
        SetView(view with { Center = new SKPoint(view.Center.X + x / view.Scale, view.Center.Y + y / view.Scale) });
        QueueDetail();
        Redraw();
    }

    private void OnZoomInClick(object sender, RoutedEventArgs e) =>
        Zoom(1.5f, new SKPoint((float)MapCanvas.ActualWidth / 2, (float)MapCanvas.ActualHeight / 2));

    private void OnZoomOutClick(object sender, RoutedEventArgs e) =>
        Zoom(1 / 1.5f, new SKPoint((float)MapCanvas.ActualWidth / 2, (float)MapCanvas.ActualHeight / 2));

    private void OnFitClick(object sender, RoutedEventArgs e)
    {
        _zoomedView = null;
        QueueDetail();
        Redraw();
    }

    private void OnLocateClick(object sender, RoutedEventArgs e)
    {
        if (PositionOnShownMap is { } position)
        {
            LookAt(ToPoint(position), 300);
        }
    }

    private void OnPopOutClick(object sender, RoutedEventArgs e) => PopOutRequested?.Invoke(this, EventArgs.Empty);

    private void OnSidePanelClick(object sender, RoutedEventArgs e) => ShowSidePanel(SidePanel.Visibility != Visibility.Visible);

    private void ShowSidePanel(bool isShown)
    {
        SidePanel.Visibility = isShown ? Visibility.Visible : Visibility.Collapsed;
        SidePanelButton.Content = isShown ? "\uE76C" : "\uE76B";
        SidePanelButton.ToolTip = isShown ? "Hide the panel" : "Show the panel";
    }

    // Tells the map whether it's in a window of its own.
    public void SetPoppedOut(bool isPoppedOut)
    {
        PopOutButton.Content = isPoppedOut ? "\uE944" : "\uE8A7";
        PopOutButton.ToolTip = isPoppedOut ? "Put the map back in the main window" : "Open the map in its own window, for a second screen";
    }

    // Drawing

    private void OnMapSizeChanged(object sender, SizeChangedEventArgs e) => QueueDetail();

    private void Redraw()
    {
        MapCanvas.InvalidateVisual();
        SceneChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnPaintSurface(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(MapScene.Background);
        if (Scene.Picture is null || MapCanvas.ActualWidth <= 0)
        {
            return;
        }

        // Everything below is in WPF's units, which are bigger than a pixel
        // when Windows is set to scale things up.
        _screenScale = (float)(e.Info.Width / MapCanvas.ActualWidth);
        canvas.Scale(_screenScale);
        var view = View;
        Scene.Draw(canvas, view, _detail is { } detail ? (detail.Image, detail.Area) : null);
        DrawScaleBar(canvas, view);
    }

    private void DrawScaleBar(SKCanvas canvas, MapViewport view)
    {
        var pixelsPerMetre = view.Scale * Scene.UnitsPerMetre;
        var metres = new[] { 5, 10, 20, 50, 100, 200, 500 }.First(m => m * pixelsPerMetre >= 60 || m == 500);
        var width = metres * pixelsPerMetre;
        using var line = new SKPaint { Color = MapScene.PlainColor, IsAntialias = true, IsStroke = true, StrokeWidth = 2 };
        using var font = MapScene.CreateFont(11);
        var y = view.Height - 34;
        canvas.DrawLine(12, y, 12 + width, y, line);
        canvas.DrawLine(12, y - 4, 12, y, line);
        canvas.DrawLine(12 + width, y - 4, 12 + width, y, line);
        MapScene.DrawText(canvas, $"{metres} m", 12 + width / 2, y - 6, SKTextAlign.Center, font, MapScene.PlainColor);
    }

    private void QueueDetail()
    {
        _detailTimer.Stop();
        _detailTimer.Start();
    }

    private void ClearDetail()
    {
        _detailRequest++;
        _detail?.Image.Dispose();
        _detail = null;
    }

    private async Task DrawDetailAsync()
    {
        _detailTimer.Stop();
        if (Scene.Picture is not { } picture || !IsVisible)
        {
            return;
        }

        var view = View;
        var scale = view.Scale * _screenScale;
        if (scale <= picture.WholeScale)
        {
            // The picture of the whole map is sharp enough.
            ClearDetail();
            Redraw();
            return;
        }

        // A bit more than what's on screen, so short moves stay sharp.
        var area = SKRect.Inflate(view.Area, view.Area.Width * 0.15f, view.Area.Height * 0.15f);
        if (!area.IntersectsWith(SKRect.Create(picture.Width, picture.Height)))
        {
            return;
        }
        area.Intersect(SKRect.Create(picture.Width, picture.Height));

        var request = ++_detailRequest;
        var image = await Task.Run(() => picture.Render(area, scale));
        if (request != _detailRequest || image is null)
        {
            image?.Dispose();
            return;
        }

        _detail?.Image.Dispose();
        _detail = (image, area, scale);
        MapCanvas.InvalidateVisual();
    }

    private double _textScale = 1;

    // The window makes everything in it bigger. The map picture undoes that for
    // itself, because stretching it would only blur it.
    public void SetTextScale(double scale)
    {
        _textScale = scale;
        MapCanvas.LayoutTransform = scale == 1 ? System.Windows.Media.Transform.Identity : new System.Windows.Media.ScaleTransform(1 / scale, 1 / scale);
    }

    private static SKPoint ToSkia(Point point) => new((float)point.X, (float)point.Y);
}
