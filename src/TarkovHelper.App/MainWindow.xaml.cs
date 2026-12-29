using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using TarkovHelper.Core;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Logs;
using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

// The app's window. This part loads the data, follows what the game is doing
// through its logs and switches between pages; each page has its own file.
public partial class MainWindow : AppWindow
{
    private readonly string _appDataFolder;
    private readonly QuestRepository _repository;
    private readonly HideoutRepository _hideoutRepository;
    private readonly AmmoRepository _ammoRepository;
    private readonly ExtractRepository _extractRepository;
    private readonly MapDetailsRepository _mapDetailsRepository;
    private readonly LootRepository _lootRepository;
    private readonly ItemRepository _itemRepository;
    private readonly GoonReportRepository _goonReports;
    private readonly SeasonRepository _seasonRepository;
    private readonly TraderRepository _traderRepository;
    private readonly TradeRepository _tradeRepository;
    private readonly WeaponPartRepository _weaponPartRepository;
    private readonly ItemPictureRepository _itemPictures;
    private readonly PlayerCharacterRepository _characterRepository;
    private readonly StashRepository _stashRepository;
    private readonly GameLogWatcher _logWatcher = new();
    private readonly AppSettings _settings;

    private List<QuestTask> _allTasks = new();
    private Dictionary<string, QuestTask> _tasksById = new();
    private Dictionary<string, List<MapExtract>> _extractsByMap = new();
    private bool _isLoaded;

    private string? _currentMapNormalizedName;

    // The same map, but telling night Factory and the like apart.
    private string? _currentMapVariantName;
    private CurrentRaid? _currentRaid;
    private GoonReport? _goonReport;

    // The game mode, and so the character, being shown: whichever the logs
    // say was played last.
    private GameMode _currentGameMode = GameMode.Regular;

    // Which mode _allTasks was actually loaded for. Can lag behind
    // _currentGameMode while a mode switch is still loading, so anything
    // that reads or saves progress for a task in _allTasks must use this.
    private GameMode _allTasksMode = GameMode.Regular;

    // watchInput: false leaves out the hotkeys and screenshot tracking, so
    // the window can be opened on test data without reacting to a game
    // that's running.
    public MainWindow(string appDataFolder, bool watchInput)
    {
        _appDataFolder = appDataFolder;
        var isFromCopy = LoadWaitingProgress(appDataFolder);
        _settings = new AppSettings(appDataFolder);
        if (isFromCopy && _settings.ScreenshotsFolder is { } folder && !Directory.Exists(folder))
        {
            // It was another PC's.
            _settings.SetScreenshotsFolder(null);
        }

        // One client for everything: it only downloads each file once when
        // several of these want it.
        var client = new JsonTarkovDevClient();
        _repository = new QuestRepository(client, appDataFolder);
        _hideoutRepository = new HideoutRepository(client, appDataFolder);
        _ammoRepository = new AmmoRepository(client, appDataFolder);
        _extractRepository = new ExtractRepository(client, appDataFolder);
        _mapDetailsRepository = new MapDetailsRepository(client, appDataFolder);
        _lootRepository = new LootRepository(client, appDataFolder);
        _itemRepository = new ItemRepository(client, appDataFolder);
        _goonReports = new GoonReportRepository(client, appDataFolder);
        _seasonRepository = new SeasonRepository(client, appDataFolder);
        _traderRepository = new TraderRepository(client, appDataFolder);
        _tradeRepository = new TradeRepository(client, appDataFolder);
        _weaponPartRepository = new WeaponPartRepository(client, appDataFolder);
        _characterRepository = new PlayerCharacterRepository(appDataFolder);
        _stashRepository = new StashRepository(appDataFolder);
        _itemPictures = new ItemPictureRepository(appDataFolder, Path.Combine(IconsPath, "images"));
        ItemIcons.DownloadedFolder = _itemPictures.Folder;
        WebPicture.Pictures = new PictureRepository(appDataFolder);

        InitializeComponent();
        GoTo(_settings.Display.MainWindow);
        _map = CreateMap();
        GearKindComboBox.ItemsSource = GearKinds.Select(k => k.Name).ToList();
        GearKindComboBox.SelectedIndex = 0;
        ScaleChanged += (_, _) =>
        {
            FitMapToScale();
            QuestTree.SetTextScale(Scale);
        };
        ShowSettings();
        SetUpQuestTree();

        Loaded += async (_, _) => await StartAsync(watchInput);
        Closing += (_, _) => SaveWindowPlaces();
        Closed += (_, _) => Stop();
    }

    private async Task StartAsync(bool watchInput)
    {
        // Quests have to load after this: it works out which ones were
        // accepted and finished while the app was closed.
        StartLogWatcher();
        if (watchInput)
        {
            StartPositionWatcher();
            StartHotkeys();
        }

        PlaceMap();
        if (!_settings.Display.HasSeenWelcome)
        {
            ShowGuide();
        }

        await Task.WhenAll(LoadEverythingAsync(forceRefresh: false), CheckForUpdatesAsync());
        await GetNewItemPicturesAsync();
    }

    private void Stop()
    {
        _isStopping = true;
        _logWatcher.Dispose();
        _positionWatcher.Dispose();
        _inputHook?.Dispose();
        _hoverLookup?.Dispose();
        _screenCapture?.Dispose();
        _overlay?.Close();
        _card?.Close();
        _briefingTimer.Stop();
        _briefingCard?.Close();
        _mapWindow?.Close();
    }

    private void SaveWindowPlaces()
    {
        _settings.Display.MainWindow = CurrentPlace;
        if (_mapWindow is not null)
        {
            _settings.Display.MapWindow = _mapWindow.CurrentPlace;
        }
        _settings.Save();
    }

    // Pages

    private TabItem PageFor(object nav) =>
        nav == MapNav ? MapPage
            : nav == RaidPlanNav ? RaidPlanPage
            : nav == ItemsNav ? ItemsPage
            : nav == KeepListNav ? KeepListPage
            : nav == KeysNav ? KeysPage
            : nav == AmmoNav ? AmmoPage
            : nav == HideoutNav ? HideoutPage
            : nav == GearNav ? GearPage
            : nav == BuildsNav ? BuildsPage
            : nav == TradersNav ? TradersPage
            : nav == SeasonNav ? SeasonPage
            : nav == SettingsNav ? SettingsPage
            : QuestsPage;

    private void OnNavChecked(object sender, RoutedEventArgs e)
    {
        // The first one is also raised while the window is being built.
        if (Pages is null)
        {
            return;
        }

        Pages.SelectedItem = PageFor(sender);
        RefreshPage();
    }

    // Everything derived from quest, hideout or character progress. Called
    // after any of them changes.
    private void OnProgressChanged()
    {
        _map.SetQuests(_allTasks);
        RebuildKeepList();
        RefreshPage();
        RefreshRaidPlanMaps();
    }

    // Only the page being looked at: the others are brought up to date when
    // they're opened. Rebuilding them all took long enough to notice.
    private void RefreshPage()
    {
        if (Pages.SelectedItem == QuestsPage)
        {
            ApplyFilter();
        }
        else if (Pages.SelectedItem == QuestTreePage)
        {
            RefreshQuestTree();
        }
        else if (Pages.SelectedItem == RaidPlanPage)
        {
            ShowRaidPlan();
        }
        else if (Pages.SelectedItem == ItemsPage)
        {
            RefreshItems();
        }
        else if (Pages.SelectedItem == KeepListPage)
        {
            RefreshKeepList();
        }
        else if (Pages.SelectedItem == KeysPage)
        {
            RefreshKeys();
        }
        else if (Pages.SelectedItem == AmmoPage)
        {
            RefreshAmmo();
        }
        else if (Pages.SelectedItem == HideoutPage)
        {
            RefreshHideout();
        }
        else if (Pages.SelectedItem == GearPage)
        {
            RefreshGear();
        }
        else if (Pages.SelectedItem == BuildsPage)
        {
            RefreshBuilds();
        }
        else if (Pages.SelectedItem == TradersPage)
        {
            RefreshTraders();
        }
        else if (Pages.SelectedItem == SeasonPage)
        {
            RefreshSeason();
        }
    }

    // Loading

    private async Task LoadEverythingAsync(bool forceRefresh)
    {
        await Task.WhenAll(
            LoadTasksAsync(forceRefresh),
            LoadHideoutAsync(forceRefresh),
            LoadItemsAsync(forceRefresh),
            LoadMapDetailsAsync(forceRefresh),
            LoadExtractsAsync(forceRefresh),
            LoadTradesAsync(forceRefresh),
            LoadLooseLootAsync(forceRefresh),
            LoadGoonReportAsync(forceRefresh),
            LoadSeasonAsync(forceRefresh),
            LoadTradersAsync(forceRefresh),
            LoadAmmoAsync(forceRefresh));
    }

    private async Task LoadTasksAsync(bool forceRefresh)
    {
        StatusText.Text = "Loading quests...";
        try
        {
            var mode = _currentGameMode;
            var tasks = await _repository.LoadTasksAsync(mode, forceRefresh);

            // The player switched mode while this was loading - the reload
            // that switch started owns the quest list now.
            if (mode != _currentGameMode)
            {
                return;
            }

            _allTasks = tasks;
            _allTasksMode = mode;
            _tasksById = QuestAvailability.IndexById(_allTasks);
            _isLoaded = true;
            ShowQuestStatus();
            FillQuestFilters();
            OnProgressChanged();
        }
        catch (Exception ex)
        {
            AppLog.Write("Loading quests", ex);
            StatusText.Text = "Couldn't load the quests. Check your internet connection, then press Refresh game data in Settings.";
        }
    }

    private async Task LoadExtractsAsync(bool forceRefresh)
    {
        try
        {
            var mode = _currentGameMode;
            var extracts = await _extractRepository.LoadExtractsAsync(mode, forceRefresh);
            if (mode != _currentGameMode)
            {
                return;
            }

            _extractsByMap = extracts;
            RefreshRaidPlanMaps();
            RefreshPage();
        }
        catch (Exception ex)
        {
            // The raid plan is still useful without extracts, and says so.
            AppLog.Write("Loading extracts", ex);
        }
    }

    // Again after each raid, which is when the player picks their next map.
    private async Task LoadGoonReportAsync(bool forceRefresh)
    {
        try
        {
            var mode = _currentGameMode;
            var reports = await _goonReports.LoadAsync(mode, forceRefresh);
            if (mode == _currentGameMode)
            {
                _goonReport = GoonReportRepository.Latest(reports, DateTime.UtcNow);
                _map.SetGoonReport(_goonReport);
                RefreshPage();
            }
        }
        catch (Exception ex)
        {
            AppLog.Write("Loading where the Goons are", ex);
        }
    }

    private async Task ReloadForCurrentCharacterAsync()
    {
        ShowCharacter();
        ForgetQuestPopups();
        _map.SetGameMode(_currentGameMode);
        await LoadEverythingAsync(forceRefresh: false);
    }

    // Following the game

    private void StartLogWatcher()
    {
        _briefingTimer.Tick += (_, _) => UpdateBriefing(WindowTools.FindGameInFront());
        _logWatcher.GameModeChanged += (_, e) => Dispatcher.Invoke(async () =>
        {
            if (_currentGameMode != e.Mode)
            {
                _currentGameMode = e.Mode;
                await ReloadForCurrentCharacterAsync();
            }
        });

        _logWatcher.MapLoading += (_, e) => Dispatcher.Invoke(() =>
        {
            RaidStatusText.Text = MapNameResolver.ToNormalizedName(e.MapNameId) is { } map ? $"Loading {MapNames.Display(map)}..." : "Loading a map...";
            StartBriefing(e);
        });

        _logWatcher.MapLoadingCancelled += (_, _) => Dispatcher.Invoke(() =>
        {
            RaidStatusText.Text = "Not in a raid";
            StopBriefing();
        });

        _logWatcher.MapLoaded += (_, e) => Dispatcher.Invoke(() =>
        {
            var normalizedName = e.MapNameId is not null ? MapNameResolver.ToNormalizedName(e.MapNameId) : null;
            RaidStatusText.Text = (normalizedName is not null ? MapNames.Display(normalizedName) : e.MapNameId ?? "Unknown map") +
                (e.IsOnline ? string.Empty : " (offline)");
            _currentMapNormalizedName = normalizedName;
            _currentMapVariantName = e.MapNameId is not null ? MapNameResolver.ToVariantName(e.MapNameId) : null;
            _currentRaid = null;
            if (e.IsKnownScav)
            {
                // Quests are for the PMC.
                StopBriefing();
            }
            ForgetRaidExtracts();
            _map.ForgetPosition();
            _map.SetRaid(_currentMapVariantName, _currentRaid);
            if (normalizedName is not null)
            {
                RefreshRaidPlanMaps(selectMap: normalizedName);
                RefreshPage();
            }
        });

        _logWatcher.RaidStarting += (_, _) => Dispatcher.Invoke(() =>
        {
            RaidStatusText.Text = "Raid starting...";
            StopBriefing();
        });

        _logWatcher.RaidStarted += (_, e) => Dispatcher.Invoke(() =>
        {
            _currentRaid = new CurrentRaid(DateTime.Now, e.IsScav);
            _map.SetRaid(_currentMapVariantName, _currentRaid);
            RaidStatusText.Text = (_currentMapNormalizedName is { } map ? $"In raid: {MapNames.Display(map)}" : "In raid") + (e.IsScav ? " (Scav)" : string.Empty);
            _isInRaid = true;
            StopBriefing();
        });

        _logWatcher.RaidExited += (_, _) => Dispatcher.Invoke(() =>
        {
            RaidStatusText.Text = "Not in a raid";
            _ = LoadGoonReportAsync(forceRefresh: false);
            _currentRaid = null;
            _map.SetRaid(_currentMapVariantName, _currentRaid);
            ForgetRaidExtracts();
            OnRaidEnded();
        });

        // Catch up on every past session that's still in the logs before
        // following the current one: EFT has no save file for quests, so
        // that's the only way to find ones accepted while this app wasn't
        // running. Collected first and saved in one go, as there can be
        // hundreds.
        var questEvents = new List<TaskStatusChangedEventArgs>();
        var charactersCreated = new List<CharacterCreatedEventArgs>();
        void CollectQuestEvent(object? _, TaskStatusChangedEventArgs e) => questEvents.Add(e);
        void CollectCharacter(object? _, CharacterCreatedEventArgs e) => charactersCreated.Add(e);

        _logWatcher.TaskStatusChanged += CollectQuestEvent;
        _logWatcher.CharacterCreated += CollectCharacter;
        _logWatcher.ReplayHistory();
        _logWatcher.TaskStatusChanged -= CollectQuestEvent;
        _logWatcher.CharacterCreated -= CollectCharacter;

        _repository.SyncWithLogs(questEvents, charactersCreated);
        foreach (var created in charactersCreated)
        {
            _hideoutRepository.StartNewCharacter(created.Mode, created.Time);
            _characterRepository.StartNewCharacter(created.Mode, created.Time);
            _stashRepository.StartNewCharacter(created.Mode, created.Time);
        }

        // Start on the character the player used last rather than always
        // loading PvP first and switching once the live logs are read.
        _currentGameMode = _logWatcher.LastReplayedGameMode ?? GameMode.Regular;
        ShowCharacter();
        _map.SetGameMode(_currentGameMode);

        _logWatcher.TaskStatusChanged += (_, e) => Dispatcher.Invoke(() => OnTaskStatusChanged(e));

        // A wipe or new season while the app is open.
        _logWatcher.CharacterCreated += (_, e) => Dispatcher.Invoke(async () =>
        {
            var isNew = _repository.StartNewCharacter(e.Mode, e.Time);
            isNew |= _hideoutRepository.StartNewCharacter(e.Mode, e.Time);
            isNew |= _characterRepository.StartNewCharacter(e.Mode, e.Time);
            isNew |= _stashRepository.StartNewCharacter(e.Mode, e.Time);
            if (isNew && e.Mode == _currentGameMode)
            {
                await ReloadForCurrentCharacterAsync();
            }
        });

        // Not found just means the game isn't installed here or hasn't been
        // started yet. The watcher keeps looking.
        if (!_logWatcher.Start())
        {
            RaidStatusText.Text = "Waiting for Tarkov to start";
        }
    }

    private void OnTaskStatusChanged(TaskStatusChangedEventArgs e)
    {
        // Only touch the on-screen task if this event belongs to the same
        // mode - the same quest ID exists in both.
        var task = e.Mode == _allTasksMode ? _allTasks.FirstOrDefault(t => t.Id is not null && QuestIds.Known(t.Id) == QuestIds.Known(e.TaskId)) : null;

        switch (e.Status)
        {
            case QuestTaskStatus.Started:
                _repository.SetTaskActive(e.TaskId, true, e.Mode);
                if (task is not null)
                {
                    task.IsActive = true;
                    task.IsComplete = false;

                    // The repository does the same with the saved copy.
                    foreach (var objective in task.Objectives)
                    {
                        objective.IsComplete = false;
                    }
                }
                break;

            case QuestTaskStatus.Finished:
                _repository.SetTaskComplete(e.TaskId, true, e.Mode);
                if (task is not null)
                {
                    task.IsComplete = true;
                    task.IsActive = false;
                    OnStepsKnown(task, task.Objectives);
                }
                break;

            case QuestTaskStatus.Failed:
                _repository.SetTaskActive(e.TaskId, false, e.Mode);
                if (task is not null)
                {
                    task.IsActive = false;
                }
                break;
        }

        OnProgressChanged();
    }

    private static string ModeName(GameMode mode) => mode switch
    {
        GameMode.Pve => "PvE",
        GameMode.PvpSeason => "PvP Season",
        _ => "PvP",
    };

    // Shared by the pages

    // Links come from downloaded data and are handed to Windows to open, so
    // only accept an actual web address.
    private static void OpenWebPage(string? link)
    {
        if (Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
    }

    private void OnWebLinkClick(object sender, RoutedEventArgs e) => OpenWebPage((sender as FrameworkElement)?.Tag as string);

    private TextBlock AddHeading(System.Windows.Controls.Panel panel, string heading)
    {
        var text = new TextBlock
        {
            Text = heading,
            Style = (Style)FindResource("SectionTitle"),
            Margin = new Thickness(0, 14, 0, 4),
        };
        panel.Children.Add(text);
        return text;
    }

    private void AddText(System.Windows.Controls.Panel panel, string text, string? brush = null)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };
        if (brush is not null)
        {
            block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        }
        panel.Children.Add(block);
    }

    // Adds a heading with lines under it, or nothing if there are none.
    private void AddSection(System.Windows.Controls.Panel panel, string heading, IEnumerable<string> lines)
    {
        var items = lines.ToList();
        if (items.Count > 0)
        {
            AddHeading(panel, heading);
            items.ForEach(i => AddText(panel, i));
        }
    }

    // The same, but each line does something when clicked.
    private void AddLinks(System.Windows.Controls.Panel panel, string heading, IEnumerable<(string Text, Action Open)> links)
    {
        var items = links.ToList();
        if (items.Count == 0)
        {
            return;
        }

        AddHeading(panel, heading);
        items.ForEach(i => AddLink(panel, i.Text, i.Open));
    }

    private void AddLink(System.Windows.Controls.Panel panel, string text, Action open)
    {
        var button = new System.Windows.Controls.Button { Content = text, Style = (Style)FindResource("LinkButton"), Margin = new Thickness(0, 2, 0, 2) };
        button.Click += (_, _) => open();
        panel.Children.Add(button);
    }

    // Row under the mouse, for a double-click on a table.
    private static T? RowAt<T>(object source) where T : class
    {
        var element = source as DependencyObject;
        while (element is not null and not DataGridRow and not System.Windows.Controls.Primitives.ButtonBase)
        {
            element = element is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        }
        return (element as DataGridRow)?.Item as T;
    }

}
