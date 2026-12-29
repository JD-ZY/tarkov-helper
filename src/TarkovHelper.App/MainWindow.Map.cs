using System.Windows;
using System.Windows.Threading;
using TarkovHelper.Core;
using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Position;

namespace TarkovHelper.App;

// Where the map is shown: as a page, in a window of its own, or as a small
// one on top of the game. Also the player's position, which moves it.
public partial class MainWindow
{
    private readonly MapView _map;
    private AppWindow? _mapWindow;
    private bool _isStopping;

    private ScreenshotPositionWatcher _positionWatcher = new();

    private MapView CreateMap()
    {
        var map = new MapView(
            new MapDataRepository(null, _appDataFolder), new MapImageRepository(_appDataFolder), _extractRepository, _mapDetailsRepository,
            _lootRepository, _settings.Display, _settings.Save);
        map.StepDone += (_, e) => OnMapStepDone(e.Task, e.Objective);
        map.ItemRequested += (_, itemId) =>
        {
            ShowItem(itemId);
            BringForward(this);
        };
        map.PopOutRequested += (_, _) => SetMapInOwnWindow(_mapWindow is null);
        map.SceneChanged += (_, _) => _overlay?.Redraw();
        return map;
    }

    // Puts the map where it was last time.
    private void PlaceMap()
    {
        if (_settings.Display.IsMapInOwnWindow)
        {
            OpenMapWindow();
        }
        else
        {
            MapHolder.Content = _map;
        }
    }

    private void SetMapInOwnWindow(bool isOwnWindow)
    {
        _settings.Display.IsMapInOwnWindow = isOwnWindow;
        _settings.Save();
        MapWindowCheckBox.IsChecked = isOwnWindow;
        if (isOwnWindow && _mapWindow is null)
        {
            OpenMapWindow();
        }
        else if (!isOwnWindow && _mapWindow is { } window)
        {
            window.Close();
        }
    }

    private void OpenMapWindow()
    {
        MapHolder.Content = null;
        MapElsewherePanel.Visibility = Visibility.Visible;
        _map.SetPoppedOut(true);
        _mapWindow = new AppWindow
        {
            Title = "TARKOV HELPER MAP",
            Icon = Icon,
            Content = _map,
            Width = 1100,
            Height = 800,
            MinWidth = 520,
            MinHeight = 400,
            ShowActivated = false,
            Topmost = _settings.Display.AlwaysOnTop,
        };
        _mapWindow.ScaleChanged += (_, _) => FitMapToScale();
        _mapWindow.SetScale(_settings.Display.TextScale);
        FitMapToScale();
        _mapWindow.GoTo(_settings.Display.MapWindow);
        _mapWindow.Closing += (_, _) =>
        {
            _settings.Display.MapWindow = _mapWindow.CurrentPlace;
            _settings.Save();
        };
        _mapWindow.Closed += (_, _) => OnMapWindowClosed();
        _mapWindow.Show();
    }

    // Closing it puts the map back in the main window.
    private void OnMapWindowClosed()
    {
        _mapWindow!.Content = null;
        _mapWindow = null;
        if (!_isStopping)
        {
            MapElsewherePanel.Visibility = Visibility.Collapsed;
            _map.SetPoppedOut(false);
            FitMapToScale();
            MapHolder.Content = _map;
            SetMapInOwnWindow(false);
        }
    }

    // The player asked for the map.
    private void ShowMap()
    {
        if (_mapWindow is { } window)
        {
            BringForward(window);
        }
        else
        {
            MapNav.IsChecked = true;
        }
    }

    public void ComeForward() => BringForward(this);

    private static void BringForward(Window window)
    {
        window.Show();
        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }
        window.Activate();
    }

    private void OnGoToMapWindowClick(object sender, RoutedEventArgs e) => ShowMap();

    private void OnDockMapClick(object sender, RoutedEventArgs e) => SetMapInOwnWindow(false);

    private void OnMapWindowSettingClick(object sender, RoutedEventArgs e) => SetMapInOwnWindow(MapWindowCheckBox.IsChecked == true);

    // The player's position

    private void OnPositionUpdated(PlayerPosition position)
    {
        PositionText.Text = $"Working. Last screenshot at {DateTime.Now:t}.";
        _map.UpdatePosition(position);
        if (_mapWindow is null)
        {
            MapNav.IsChecked = true;
        }

        var window = _mapWindow ?? this;
        var isOneScreen = System.Windows.Forms.Screen.AllScreens.Length == 1;
        switch (_settings.Display.BringMapToFront)
        {
            case MapInFront.Never:
                break;

            // The small map is on top of the game already.
            case MapInFront.Automatic when isOneScreen && _settings.Display.IsOverlayOn:
                break;

            case MapInFront.Automatic when !isOneScreen:
                // Tarkov keeps the keyboard and mouse. If the map is on the
                // game's screen it would be in the way, so it's left alone.
                if (window.WindowState != WindowState.Minimized && !IsOnGameScreen(window))
                {
                    WindowTools.RaiseWithoutFocus(window);
                }
                break;

            default:
                BringForward(window);
                break;
        }
    }

    private static bool IsOnGameScreen(Window window)
    {
        if (WindowTools.FindGameInFront() is not { } game)
        {
            return false;
        }

        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        return System.Windows.Forms.Screen.FromHandle(handle).DeviceName == System.Windows.Forms.Screen.FromHandle(game).DeviceName;
    }

    private void StartPositionWatcher()
    {
        _positionWatcher.PositionUpdated += (_, position) => Dispatcher.Invoke(() => OnPositionUpdated(position));
        _positionWatcher.FolderFound += (_, _) => Dispatcher.Invoke(ShowPositionReady);

        // Most likely a different version or language of the game writing the
        // name another way. Showing it makes that something a player can report.
        _positionWatcher.UnparseableScreenshot += (_, filename) => Dispatcher.Invoke(() =>
            PositionText.Text = $"Couldn't find a position in \"{filename}\"");

        // The folder only exists once the player has taken a screenshot, so
        // it's normal for it to be missing at first. The watcher keeps looking.
        if (_positionWatcher.StartWithRetry(_settings.ScreenshotsFolder))
        {
            ShowPositionReady();
        }
        else
        {
            PositionText.Text = "Screenshots folder not found yet. Take one in Tarkov, or choose the folder if you've moved it.";
        }
    }

    private void ShowPositionReady() => PositionText.Text = "Ready. Take a screenshot in a raid.";

    private void OnChooseScreenshotsFolderClick(object sender, RoutedEventArgs e)
    {
        using var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Select your Escape From Tarkov Screenshots folder",
            UseDescriptionForTitle = true,
        };

        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            _settings.SetScreenshotsFolder(dialog.SelectedPath);
            _positionWatcher.Dispose();
            _positionWatcher = new ScreenshotPositionWatcher();
            StartPositionWatcher();
        }
    }

    // On top of the game

    private OverlayMap? _overlay;
    private OverlayCard? _card;
    private DispatcherTimer? _overlayTimer;
    private DateTime _tryOverlayUntil;

    // Checks once a second whether the game is in front, and only while the
    // small map is switched on.
    private void UpdateOverlay()
    {
        var isTrying = DateTime.Now < _tryOverlayUntil;
        if (!_settings.Display.IsOverlayOn && !isTrying)
        {
            _overlayTimer?.Stop();
            _overlay?.Hide();
            return;
        }

        if (_overlayTimer is null)
        {
            _overlayTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _overlayTimer.Tick += (_, _) => UpdateOverlay();
        }
        _overlayTimer.Start();

        var game = WindowTools.FindGameInFront();
        if (isTrying || (game is not null && _map.IsShowingPlayer))
        {
            _overlay ??= new OverlayMap(_map, _settings.Display);
            _overlay.ShowOver(game is { } window ? WindowTools.PlaceOf(window) : null);
        }
        else
        {
            _overlay?.Hide();
        }
    }

    private void ToggleOverlay()
    {
        _settings.Display.IsOverlayOn = !_settings.Display.IsOverlayOn;
        _settings.Save();
        OverlayCheckBox.IsChecked = _settings.Display.IsOverlayOn;
        UpdateOverlay();
        if (_settings.Display.IsOverlayOn && !_map.IsShowingPlayer)
        {
            ShowCard("Small map is on", "Take a screenshot in a raid and it will show up.");
        }
    }

    private void OnTryOverlayClick(object sender, RoutedEventArgs e)
    {
        _tryOverlayUntil = DateTime.Now.AddSeconds(8);
        UpdateOverlay();
    }

    private void ShowCard(string title, string text, string more = "", string? itemId = null, bool isKeep = false)
    {
        _card ??= new OverlayCard();
        var game = WindowTools.FindGameInFront();
        _card.ShowOver(game is { } window ? WindowTools.PlaceOf(window) : null, title, text, more, itemId, isKeep);
    }
}
