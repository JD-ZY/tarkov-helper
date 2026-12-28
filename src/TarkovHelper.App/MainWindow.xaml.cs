using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TarkovHelper.Core;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Logs;
using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;
using TarkovHelper.Core.Position;

namespace TarkovHelper.App;

public partial class MainWindow : Window
{
    private readonly QuestRepository _repository;
    private readonly HideoutRepository _hideoutRepository;
    private readonly AmmoRepository _ammoRepository;
    private readonly ExtractRepository _extractRepository;
    private readonly MapDetailsRepository _mapDetailsRepository;
    private readonly RaidKitRepository _raidKitRepository;
    private readonly PlayerCharacterRepository _characterRepository;
    private readonly JsonTarkovDevClient _itemNamesClient = new();
    private readonly GameLogWatcher _logWatcher = new();
    private readonly AppSettings _settings;
    private readonly UpdateChecker _updateChecker = new("JD-ZY", "tarkov-helper");
    private readonly SelfUpdater _selfUpdater = new();
    private UpdateInfo? _pendingUpdate;
    private string? _pendingUpdateZipPath;
    private ScreenshotPositionWatcher _positionWatcher = new();
    private readonly string _appDataFolder;
    private List<QuestTask> _allTasks = new();
    private List<HideoutStation> _allStations = new();
    private Dictionary<string, string> _itemNames = new();
    private Dictionary<string, ItemDetails> _itemDetails = new();
    private Dictionary<string, QuestTask> _tasksById = new();
    private bool _isLoaded;
    private MapWindow? _mapWindow;
    private string? _currentMapNormalizedName;

    // The same map, but telling night Factory and the like apart.
    private string? _currentMapVariantName;
    private RaidClock? _raidClock;

    // Tracks which mode's quest data is currently loaded, driven live by
    // GameLogWatcher.GameModeChanged (parsed from application.log's
    // "Session mode: ..." line). Starts Regular since that's the more
    // common case and matches every existing install's unsuffixed cache/
    // progress files - if the player is actually in PvE, the mode-change
    // event fires and reloads before they'd notice, same startup race
    // every other live-log-driven field here already has.
    private GameMode _currentGameMode = GameMode.Regular;

    // Which mode _allTasks was actually loaded for. Can lag behind
    // _currentGameMode while a mode switch is still loading, so anything
    // that reads or saves progress for a task in _allTasks must use this.
    private GameMode _allTasksMode = GameMode.Regular;

    // Which character _allStations' levels belong to.
    private GameMode _allStationsMode = GameMode.Regular;

    // The map the map window is actually displaying, which can differ from
    // _currentMapNormalizedName (the live raid map) once the user picks a
    // different map from MapWindow's dropdown - objective markers must be
    // filtered against whichever map is really on screen, not the raid map,
    // or markers would silently vanish while browsing a different map.
    private string? _displayedMapNormalizedName;
    private GlobalInputHook? _itemLookupInputHook;
    private ItemHoverLookup? _hoverLookup;
    private DxgiScreenCapture? _screenCapture;

    // Set by the hover-lookup hotkey to the exact matched item's ID, so
    // ApplyFilter can use the reliable ID-based FindQuestNeedsForItemId
    // lookup instead of substring-matching the item name against
    // objective description text - real bug fixed: text search missed
    // "Car battery" against Car Repair's "Find Car batteries in raid"
    // description (singular vs. plural), and never included quests that
    // aren't active yet at all, since FindTasksReferencingItem was the
    // only lookup ever wired into the search box despite
    // FindQuestNeedsForItemId already existing and covering both gaps.
    // Cleared whenever the user types a search manually, since a
    // hand-typed query has no known item ID to look up by.
    private string? _itemLookupItemId;

    public MainWindow()
        : this(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TarkovHelper"),
            watchInput: true)
    {
    }

    // watchInput: false leaves out the item-lookup hotkey and screenshot
    // tracking, so the window can be opened on test data without reacting
    // to a game that's running.
    public MainWindow(string appDataFolder, bool watchInput)
    {
        InitializeComponent();

        _appDataFolder = appDataFolder;
        _repository = new QuestRepository(new JsonTarkovDevClient(), _appDataFolder);
        _hideoutRepository = new HideoutRepository(new JsonTarkovDevClient(), _appDataFolder);
        _ammoRepository = new AmmoRepository(new JsonTarkovDevClient(), _appDataFolder);
        _extractRepository = new ExtractRepository(new JsonTarkovDevClient(), _appDataFolder);
        _mapDetailsRepository = new MapDetailsRepository(new JsonTarkovDevClient(), _appDataFolder);
        _raidKitRepository = new RaidKitRepository(_appDataFolder);
        _characterRepository = new PlayerCharacterRepository(_appDataFolder);
        _settings = new AppSettings(_appDataFolder);

        // Order matters: wire the log watcher's event handlers and replay
        // history BEFORE quests load, so ReplayHistory's TaskStatusChanged
        // events land in QuestRepository's persisted active/completed sets
        // in time for LoadTasksAsync's ApplyLocalProgress to pick them up -
        // otherwise a first-ever run would show 0 active quests until the
        // next full app restart.
        Loaded += (_, _) => StartLogWatcher();
        Loaded += async (_, _) => await LoadTasksAsync(forceRefresh: false);
        Loaded += async (_, _) => await LoadExtractsAsync();
        Loaded += async (_, _) => await LoadHideoutAsync(forceRefresh: false);
        Loaded += async (_, _) => await LoadAmmoAsync(forceRefresh: false);
        Loaded += async (_, _) => await LoadItemNamesAsync();
        if (watchInput)
        {
            Loaded += (_, _) => StartPositionWatcher();
            Loaded += (_, _) => StartItemLookupHotkey();
        }
        Loaded += async (_, _) => await CheckForUpdatesAsync();
        Closed += (_, _) => _logWatcher.Dispose();
        Closed += (_, _) => _positionWatcher.Dispose();
        Closed += (_, _) => _itemLookupInputHook?.Dispose();
        Closed += (_, _) => _hoverLookup?.Dispose();
        Closed += (_, _) => _screenCapture?.Dispose();
    }

    // Set whenever the item-name catalog fails to load, so a caller can
    // tell "OCR read the wrong text" apart from "OCR read the right text,
    // but had nothing to match it against" - previously this failure was
    // swallowed entirely with no visible trace, confirmed as the real
    // cause of a specific miss ("Set of files \"Master\"" OCR'd perfectly
    // from a real capture, but matched nothing because tarkov.dev's
    // items_en endpoint returned 404 at the time and the empty-dictionary
    // fallback silently disabled OCR-based matching for the whole
    // session, with no error surfaced anywhere).
    public string? LastItemNamesLoadError { get; private set; }

    private string ItemNamesCacheFilePath => Path.Combine(_appDataFolder, "item-names-cache.json");

    private GameMode? _itemPricesMode;

    // PvE has its own flea market, so its own prices.
    private async Task LoadItemPricesAsync()
    {
        var mode = _currentGameMode;
        _itemPricesMode = mode;
        var details = await _itemNamesClient.GetItemDetailsAsync(mode);

        // The player may have switched mode while this was loading.
        if (_itemPricesMode == mode)
        {
            _itemDetails = details;
        }
    }

    private async Task ReloadItemPricesIfModeChangedAsync()
    {
        // Not loaded yet, or the prices are the same: PvP Season has none of its own.
        if (_itemPricesMode is not { } loaded || (loaded == GameMode.Pve) == (_currentGameMode == GameMode.Pve))
        {
            return;
        }

        // Better no prices than another game mode's.
        _itemDetails = new Dictionary<string, ItemDetails>();
        try
        {
            await LoadItemPricesAsync();
        }
        catch (Exception)
        {
            // The item lookup says there's no price data.
        }
    }

    private async Task LoadItemNamesAsync()
    {
        // Real bug this retry loop fixes: tarkov.dev's item data endpoint
        // is occasionally unavailable (confirmed directly - a live request
        // returned 404 during investigation of a real missed lookup), and
        // the previous single-attempt fetch treated that exactly the same
        // as a permanent failure - falling back to an empty name
        // dictionary for the rest of the session, silently disabling
        // OCR-based item lookup entirely until the app was restarted.
        // Retrying with backoff gives a transient outage a real chance to
        // resolve within the same session instead of requiring a restart.
        const int maxAttempts = 3;
        Exception? lastError = null;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                _itemNames = await _itemNamesClient.GetItemNamesAsync();
                await LoadItemPricesAsync();
                LastItemNamesLoadError = null;

                try
                {
                    await File.WriteAllTextAsync(
                        ItemNamesCacheFilePath,
                        System.Text.Json.JsonSerializer.Serialize(_itemNames));
                }
                catch (IOException)
                {
                    // Best-effort - a failed cache write must not fail an
                    // otherwise-successful live fetch.
                }

                return;
            }
            catch (Exception ex)
            {
                lastError = ex;
                if (attempt < maxAttempts)
                {
                    await Task.Delay(TimeSpan.FromSeconds(2 * attempt));
                }
            }
        }

        // Real bug this disk-cache fallback fixes: unlike quest/hideout
        // data (which persist a cache and fall back to yesterday's data on
        // fetch failure), the item-name dictionary used for OCR-based item
        // lookup had NO disk cache at all - it was fetched fresh every
        // launch, so a fetch failure meant OCR matching was completely
        // disabled for the whole session with nothing to fall back to,
        // even with the retry above. Falling back to a locally cached copy
        // (from any earlier successful launch) degrades this to "slightly
        // stale item names" instead of "item lookup off entirely" -
        // matching the same resilience quests/hideout already have.
        try
        {
            if (File.Exists(ItemNamesCacheFilePath))
            {
                var cached = await File.ReadAllTextAsync(ItemNamesCacheFilePath);
                var parsed = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(cached);
                if (parsed is { Count: > 0 })
                {
                    _itemNames = parsed;
                    _itemDetails = new Dictionary<string, ItemDetails>();
                    LastItemNamesLoadError = $"using cached item names from a previous session - live fetch failed ({lastError?.Message ?? "unknown error"})";
                    return;
                }
            }
        }
        catch (Exception)
        {
            // Fall through to the empty-dictionary fallback below - a
            // corrupt/unreadable cache is no better than no cache.
        }

        // Item lookup is a display enhancement, not core functionality -
        // still fail soft (the hotkey falls back to icon matching rather
        // than throwing), but the failure is now visible via
        // LastItemNamesLoadError instead of silently swallowed.
        _itemNames = new Dictionary<string, string>();
        _itemDetails = new Dictionary<string, ItemDetails>();
        LastItemNamesLoadError = lastError?.Message ?? "unknown error";
    }

    // The tessdata folder ships alongside the exe (CopyToOutputDirectory in
    // the csproj) - resolved relative to the running assembly so it works
    // both from the build output and from a published single-file exe,
    // where AppContext.BaseDirectory is the folder the exe was extracted
    // next to, not a path inside the bundled exe itself.
    private static string TessdataPath => Path.Combine(AppContext.BaseDirectory, "tessdata");
    private static string IconsPath => Path.Combine(AppContext.BaseDirectory, "icons");

    private void StartItemLookupHotkey()
    {
        try
        {
            var diagnosticsPath = Path.Combine(_appDataFolder, "diagnostics");
            _screenCapture = new DxgiScreenCapture();
            _hoverLookup = new ItemHoverLookup(TessdataPath, IconsPath, diagnosticsPath, _screenCapture);

            // Default Alt+Click, not a hover+hotkey - deliberately
            // click/key-triggered (fires on button-down/key-down) so the
            // capture happens at the moment of the press, before EFT's
            // item-name tooltip has had time to render/settle. Real bug
            // this fixes: reacting to an ALREADY-hovering cursor (the old
            // Ctrl+Alt+I hotkey model) let the tooltip fully render and
            // settle exactly where it's most likely to overlap the
            // hovered cell, corrupting the grid-detection/template-match
            // crop and producing wildly wrong matches (a magazine matched
            // to an unrelated armor plate). This is the same interaction
            // model RatScanner itself uses (Shift+Click) for exactly this
            // reason. User-configurable via ItemLookupHotkeyButton -
            // GlobalInputHook.Binding is read from AppSettings if a custom
            // one was saved, otherwise falls back to Alt+LeftClick.
            _itemLookupInputHook = new GlobalInputHook();
            if (_settings.ItemLookupBinding is { } savedBinding)
            {
                _itemLookupInputHook.Binding = ParseSavedBinding(savedBinding);
            }

            _itemLookupInputHook.TriggerActivated += (_, _) => OnItemLookupHotkeyPressed();
            UpdateItemLookupHotkeyButtonText();
            StartQuestScreenHotkey(_itemLookupInputHook);

            if (!_itemLookupInputHook.IsInstalled)
            {
                RaidStatusText.Text = "Item lookup unavailable - couldn't install input hook";
            }
        }
        catch (Exception ex)
        {
            // Tesseract failing to initialize (e.g. corrupted tessdata,
            // missing native DLL) shouldn't take down the rest of the app -
            // this feature just won't be available.
            RaidStatusText.Text = $"Item lookup unavailable: {ex.Message}";
        }
    }

    private static InputBinding ParseSavedBinding((string Kind, int KeyCode, string MouseButton, string Modifier) saved)
    {
        var kind = Enum.TryParse<InputKind>(saved.Kind, out var parsedKind) ? parsedKind : InputKind.MouseButton;
        var mouseButton = Enum.TryParse<MouseButton>(saved.MouseButton, out var parsedButton) ? parsedButton : MouseButton.Left;
        var modifier = Enum.TryParse<ModifierKey>(saved.Modifier, out var parsedModifier) ? parsedModifier : ModifierKey.Alt;
        return new InputBinding(kind, saved.KeyCode, mouseButton, modifier);
    }

    private void UpdateItemLookupHotkeyButtonText()
    {
        if (_itemLookupInputHook is not null)
        {
            ItemLookupHotkeyButton.Content = $"Item lookup: {_itemLookupInputHook.Binding}";
        }
    }

    // "Click a button, it looks out for your next input, and that becomes
    // your keybind" - arms GlobalInputHook's one-shot capture mode, then
    // saves whatever key or mouse button (plus modifier) the user presses
    // next as the new trigger, live (no restart needed) and persisted via
    // AppSettings so it survives the next launch.
    private void OnChangeItemLookupHotkeyClick(object sender, RoutedEventArgs e)
    {
        if (_itemLookupInputHook is null)
        {
            return;
        }

        ItemLookupHotkeyButton.Content = "Press any key or click...";
        ItemLookupHotkeyButton.IsEnabled = false;

        _itemLookupInputHook.CaptureNextInput(captured =>
        {
            // The hook invokes this callback from its own low-level hook
            // thread, not the UI thread - every UI/settings touch below
            // must be marshaled back via Dispatcher or WPF throws.
            Dispatcher.Invoke(() =>
            {
                _itemLookupInputHook.Binding = captured;
                _settings.SetItemLookupBinding(
                    captured.Kind.ToString(),
                    captured.KeyCode,
                    captured.MouseButtonValue.ToString(),
                    captured.Modifier.ToString());

                UpdateItemLookupHotkeyButtonText();
                ItemLookupHotkeyButton.IsEnabled = true;
            });
        });
    }

    // Drives the existing search box + "search as item" flow instead of a
    // separate popup window - reuses UI that already exists and is already
    // tested by hand, and avoids introducing a second window with its own
    // lifecycle (a standalone always-on-top result popup was tried first
    // and repeatedly crashed on WPF window-deactivation reentrancy edge
    // cases - see git history/ItemLookupPopup, since removed). Result
    // details (price, hideout needs) go in ItemLookupResultBanner - a
    // prominent, high-contrast panel above the quest grid - rather than
    // the small gray top-bar StatusText, which was easy to miss entirely.
    private void OnItemLookupHotkeyPressed()
    {
        if (_hoverLookup is null)
        {
            return;
        }

        // ItemHoverLookup tries icon template matching first (reliable in
        // dense stash/inventory grids, where pure OCR previously confused
        // neighboring item captions only ~60px apart) and falls back to
        // OCR (which already works for the single floating tooltip shown
        // when hovering loot in a raid, where there's no grid to detect).
        var match = _hoverLookup.Resolve(_itemNames);

        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }
        Activate();

        if (match is null)
        {
            ItemLookupResultBanner.Visibility = Visibility.Collapsed;
            var diagnostic = _hoverLookup.LastIconMatchDiagnostic;
            if (LastItemNamesLoadError is { } loadError)
            {
                // Surfaced ahead of the icon-match diagnostic: if the item
                // name catalog never loaded, OCR-based matching (which
                // runs first) had nothing to match against no matter how
                // correctly it read the on-screen text - worth knowing
                // that distinctly from "OCR/icon-matching itself failed."
                diagnostic = diagnostic is null
                    ? $"item name list failed to load ({loadError})"
                    : $"item name list failed to load ({loadError}); {diagnostic}";
            }

            StatusText.Text = diagnostic is not null
                ? $"Item lookup: couldn't identify an item near the cursor ({diagnostic})"
                : "Item lookup: couldn't identify an item near the cursor";
            return;
        }

        var (itemId, itemName, _, _) = match.Value;
        ShowItemLookupResult(itemId, itemName);
    }

    // Populates and shows ItemLookupResultBanner for a known item ID/name -
    // shared by both the Alt+Click hover hotkey (OnItemLookupHotkeyPressed,
    // above) and the top-bar autocomplete search box
    // (OnItemSearchSelectionChanged, below), so picking an item by typing
    // its name produces the exact same price/hideout-need result the
    // hotkey does, not a separate/lesser display.
    private void ShowItemLookupResult(string itemId, string itemName)
    {
        // Set the banner's own name text and _itemLookupItemId BEFORE
        // touching SearchBox.Text - that assignment fires TextChanged ->
        // ApplyFilter synchronously, and ApplyFilter both compares the new
        // search text against ItemLookupResultName.Text (to decide whether
        // to collapse the banner as stale) and reads _itemLookupItemId (to
        // use the reliable ID-based lookup instead of text search). Setting
        // both first keeps that logic correct regardless of ordering
        // elsewhere in this method.
        ItemLookupResultName.Text = itemName;
        _itemLookupItemId = itemId;
        ItemLookupModeCheckBox.IsChecked = true;
        SearchBox.Text = itemName;

        // Show all quests so ones that need this item but
        // aren't started yet (or are still locked behind a prerequisite)
        // show up too - a "keep or sell" decision needs the full picture,
        // not just what's immediately actionable.
        QuestViewComboBox.SelectedIndex = (int)QuestView.All;

        ItemLookupResultVerdict.Text = _keepList.Count > 0
            ? KeepList.Describe(itemId, _keepList) is { Length: > 0 } verdict ? verdict : "Money: spend or save it"
            : "Can't tell whether to keep it yet: quest or hideout data hasn't loaded";

        var priceParts = new List<string>();
        if (_itemDetails.TryGetValue(itemId, out var details))
        {
            if (details.FleaPriceRub is { } fleaPrice)
            {
                priceParts.Add($"Flea: ~{fleaPrice:N0}₽");
            }
            if (details.BestTraderOffer is { } bestOffer)
            {
                priceParts.Add($"Best trader: {bestOffer.TraderName} {bestOffer.PriceRub:N0}₽");
            }
        }
        ItemLookupResultPrices.Text = priceParts.Count > 0
            ? string.Join("   ", priceParts) + (_currentGameMode == GameMode.PvpSeason ? "   (normal PvP prices, the season's may differ)" : string.Empty)
            : "No price data available";

        var hasFeeDiscount = _allStations.Any(s => s.NormalizedName == "intelligence-center" && s.CurrentLevel >= 3);
        var value = details is not null ? ItemValue.Describe(details, _character.Level, hasFeeDiscount) : string.Empty;
        ItemLookupResultValue.Text = value;
        ItemLookupResultValue.Visibility = value.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        var hideoutNeeds = ItemLookup.FindHideoutNeedsForItemId(_allStations, itemId);
        ItemLookupResultHideout.Text = hideoutNeeds.Count > 0
            ? "Hideout: " + string.Join(", ", hideoutNeeds
                .OrderByDescending(n => n.IsAvailableNow)
                .Select(n => $"{n.SourceName} {n.DetailText}" + (n.IsAvailableNow ? string.Empty : " (later)")))
            : string.Empty;

        ItemLookupResultBanner.Visibility = Visibility.Visible;

        // The result banner lives inside the Quests & Item Lookup tab, so
        // switching to that tab when a search-box selection is made means
        // the result is actually visible immediately, not hidden behind
        // whichever tab (e.g. Ammo) happened to be open when the user
        // typed the search.
        QuestsTabItem.IsSelected = true;
    }

    // Guards against ComboBox's own SelectionChanged firing while THIS
    // handler is still repopulating ItemsSource in response to typing -
    // WPF can raise a spurious SelectionChanged (selection cleared, then
    // re-set) as a side effect of swapping ItemsSource out from under an
    // open dropdown, which would otherwise re-enter
    // OnItemSearchSelectionChanged with a stale/irrelevant selection.
    private bool _isRepopulatingItemSearch;

    private void OnItemSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        // Real bug this guard fixes: OnItemSearchSelectionChanged sets
        // .Text as part of its own post-selection cleanup, which fires
        // this handler synchronously (TextBoxBase.TextChanged) - without
        // this check, that cleanup's Text assignment was treated as a
        // brand new search, re-filtering _itemNames and reopening the
        // dropdown right after OnItemSearchSelectionChanged had just
        // closed it.
        if (_isRepopulatingItemSearch)
        {
            return;
        }

        var query = ItemSearchComboBox.Text;
        if (string.IsNullOrWhiteSpace(query) || query.Length < 2)
        {
            // Real bug this length gate avoids: filtering the full
            // ~5000-item catalog against a single typed character matches
            // hundreds of items, which is both slow to render and useless
            // as a narrowed-down choice - wait for at least 2 characters
            // before populating the dropdown at all.
            ItemSearchComboBox.ItemsSource = null;
            ItemSearchComboBox.IsDropDownOpen = false;
            return;
        }

        var matches = _itemNames
            .Where(kv => kv.Value.Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderBy(kv => kv.Value.IndexOf(query, StringComparison.OrdinalIgnoreCase))
            .ThenBy(kv => kv.Value.Length)
            .Take(25)
            .Select(kv => new ItemSearchEntry(kv.Key, kv.Value))
            .ToList();

        _isRepopulatingItemSearch = true;
        try
        {
            ItemSearchComboBox.ItemsSource = matches;
            // Re-set after ItemsSource swap: assigning ItemsSource on an
            // editable ComboBox can otherwise overwrite the text the user
            // is actively typing with the empty/first-item value.
            ItemSearchComboBox.Text = query;

            // Real bug this fixes: opening the dropdown (IsDropDownOpen =
            // true, below) makes WPF auto-select the ENTIRE text of the
            // editable part as a side effect of the popup taking focus -
            // confirmed directly (typing a 3rd character replaced
            // everything already typed, because it landed on top of a
            // full-text selection, not an appended keystroke). Setting
            // SelectionStart alone doesn't clear SelectionLength, and
            // doing it BEFORE IsDropDownOpen is set doesn't survive that
            // side effect anyway - the fix has to explicitly clear the
            // selection to a zero-length caret AFTER the dropdown is
            // opened, undoing WPF's auto-select-all on the same
            // dispatcher pass rather than racing it.
            ItemSearchComboBox.IsDropDownOpen = matches.Count > 0;

            if (ItemSearchComboBox.Template.FindName("PART_EditableTextBox", ItemSearchComboBox) is TextBox editableTextBox)
            {
                editableTextBox.SelectionStart = query.Length;
                editableTextBox.SelectionLength = 0;
            }
        }
        finally
        {
            _isRepopulatingItemSearch = false;
        }
    }

    private void OnItemSearchSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isRepopulatingItemSearch)
        {
            return;
        }

        if (ItemSearchComboBox.SelectedItem is not ItemSearchEntry selected)
        {
            return;
        }

        ShowItemLookupResult(selected.Id, selected.Name);

        // Real bug this guard fixes: setting .Text on an editable
        // ComboBox fires TextBoxBase.TextChanged synchronously (re-
        // entering OnItemSearchTextChanged), which - since ItemsSource
        // had already been nulled out on the line before - filtered
        // _itemNames fresh against the picked name and reopened the
        // dropdown right after this method had just closed it. Wrapping
        // both mutations in the same reentrancy flag OnItemSearchTextChanged
        // already checks makes it a no-op during this cleanup, the same
        // way it's already a no-op during the initial populate.
        _isRepopulatingItemSearch = true;
        try
        {
            // Clear so the box shows the picked name cleanly (via
            // ShowItemLookupResult -> SearchBox.Text, a separate control)
            // and is ready for the next search rather than leaving the
            // dropdown open on a stale, already-acted-on match list.
            ItemSearchComboBox.ItemsSource = null;
            ItemSearchComboBox.Text = selected.Name;
            ItemSearchComboBox.IsDropDownOpen = false;
        }
        finally
        {
            _isRepopulatingItemSearch = false;
        }
    }

    private readonly record struct ItemSearchEntry(string Id, string Name);

    private async Task LoadHideoutAsync(bool forceRefresh)
    {
        HideoutStatusText.Text = "Loading hideout data...";
        RefreshHideoutButton.IsEnabled = false;

        try
        {
            var mode = _currentGameMode;
            var stations = await _hideoutRepository.LoadStationsAsync(mode, forceRefresh);

            // The player switched mode while this was loading - see LoadTasksAsync.
            if (mode != _currentGameMode)
            {
                return;
            }

            _allStations = stations;
            _allStationsMode = mode;
            HideoutGrid.ItemsSource = stations
                .OrderBy(s => s.Name)
                .Select(s => new HideoutStationRow(s))
                .ToList();
            HideoutStatusText.Text = $"{ModeName(mode)} hideout. Click a \"Current Level\" to set it; Tarkov doesn't record it where this app can read it.";
            OnProgressChanged();
        }
        catch (Exception ex)
        {
            HideoutStatusText.Text = $"Failed to load hideout data: {ex.Message}";
        }
        finally
        {
            RefreshHideoutButton.IsEnabled = true;
        }
    }

    private async void OnRefreshHideoutClick(object sender, RoutedEventArgs e) =>
        await LoadHideoutAsync(forceRefresh: true);

    // Full, unfiltered set from the last successful load - kept so the
    // search box (OnAmmoSearchTextChanged) can re-filter/re-group without
    // a fresh network fetch on every keystroke.
    private List<AmmoRow> _allAmmoRows = new();

    private async Task LoadAmmoAsync(bool forceRefresh)
    {
        AmmoStatusText.Text = "Loading ammo data...";
        RefreshAmmoButton.IsEnabled = false;

        try
        {
            var ammo = await _ammoRepository.LoadAmmoAsync(forceRefresh);
            _allAmmoRows = ammo
                .Select(a => new AmmoRow(a))
                .OrderBy(r => r.Caliber)
                .ThenByDescending(r => r.PenetrationPower)
                .ToList();

            ApplyAmmoFilter();
            AmmoStatusText.Text = $"{ammo.Count} rounds loaded";
        }
        catch (Exception ex)
        {
            AmmoStatusText.Text = $"Failed to load ammo data: {ex.Message}";
        }
        finally
        {
            RefreshAmmoButton.IsEnabled = true;
        }
    }

    // Filters _allAmmoRows by name/caliber against AmmoSearchBox's current
    // text, then re-groups the result - called on load, on refresh, and on
    // every search-box keystroke, so a search never needs a fresh fetch.
    // Real bug this fixes: the ammo tab had no way to narrow ~200 rounds
    // down to a specific caliber/name at all - every group had to be
    // scrolled through manually to find one round.
    private void ApplyAmmoFilter()
    {
        var query = AmmoSearchBox.Text;
        var buyableOnly = AmmoBuyableCheckBox.IsChecked == true;
        var completedQuests = _allTasks.Where(t => t.IsComplete).Select(t => t.Name).ToHashSet();
        var filtered = _allAmmoRows
            .Where(r => string.IsNullOrWhiteSpace(query)
                || r.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || r.Caliber.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Where(r => !buyableOnly || AmmoGuide.CanBuy(r.AmmoData, _character.TraderLevel, completedQuests))
            .ToList();

        // DataGrid grouping requires an ICollectionView with a
        // GroupDescription, not a plain List<T> assigned directly
        // (that's sufficient for the ungrouped Quest/Hideout grids, but
        // grouping is opt-in via CollectionViewSource) - grouped by
        // Caliber to match the requested "ammo chart grouped by ammo
        // type" layout; rows within each caliber are already
        // pre-sorted by penetration power (highest first) from
        // LoadAmmoAsync, and filtering preserves that order since it's
        // a plain Where() over an already-sorted list.
        var view = System.Windows.Data.CollectionViewSource.GetDefaultView(filtered);
        view.GroupDescriptions.Clear();
        view.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(nameof(AmmoRow.Caliber)));
        AmmoGrid.ItemsSource = view;
    }

    private void OnAmmoBuyableChanged(object sender, RoutedEventArgs e) => ApplyAmmoFilter();

    private void OnAmmoSearchTextChanged(object sender, TextChangedEventArgs e) => ApplyAmmoFilter();

    private async void OnRefreshAmmoClick(object sender, RoutedEventArgs e) =>
        await LoadAmmoAsync(forceRefresh: true);

    private void OnHideoutCellEditEnding(object? sender, System.Windows.Controls.DataGridCellEditEndingEventArgs e)
    {
        // Fires before the binding commits the new value to the row, so
        // persist on the next dispatcher pass once CurrentLevel has
        // actually been updated by the binding.
        if (e.Row.Item is not HideoutStationRow row)
        {
            return;
        }

        var mode = _allStationsMode;
        Dispatcher.InvokeAsync(() =>
        {
            _hideoutRepository.SetStationLevel(row.Station.Id, row.CurrentLevel, mode);
            RefreshKeepList();
        });
    }

    private void OnOpenMapClick(object sender, RoutedEventArgs e) => ShowMapWindow();

    // Creates the map window if it doesn't exist yet (or was closed), then
    // brings it to front - shared by the manual "Open map" button and by
    // ShowMapOnScreenshot below, which calls this automatically every time
    // a position update arrives so the map surfaces the same way the item
    // lookup hotkey brings the main window forward.
    private void ShowMapWindow()
    {
        if (_mapWindow is null || !_mapWindow.IsLoaded)
        {
            _mapWindow = new MapWindow(_appDataFolder, _extractRepository, _mapDetailsRepository);
            _mapWindow.SetGameMode(_currentGameMode);
            _mapWindow.SetRaid(_currentMapVariantName, _raidClock);
            _mapWindow.Closed += (_, _) => _mapWindow = null;
            _mapWindow.MapSelectionChanged += OnMapWindowSelectionChanged;
            _mapWindow.StepDone += (_, e) => OnRouteStepDone(e.Task, e.Objective);
            _mapWindow.CarriedChanged += (_, e) =>
            {
                _raidKitRepository.SetCarried(e.NeedId, e.IsCarried, _allTasksMode);
                UpdateObjectiveMarkers();
            };
            _displayedMapNormalizedName = _currentMapNormalizedName;
            if (_currentMapNormalizedName is not null)
            {
                _ = _mapWindow.SetCurrentMapAsync(_currentMapNormalizedName);
            }

            UpdateObjectiveMarkers();
        }

        _mapWindow.Show();
        _mapWindow.Activate();
    }

    // Recomputes which active-quest objectives have a known position on the
    // currently DISPLAYED map (which may differ from the live raid map if
    // the user picked a different one from MapWindow's dropdown) and pushes
    // them to the map window - called whenever quests load/change, or the
    // displayed map changes, since either input can change the result.
    private void UpdateObjectiveMarkers()
    {
        if (_mapWindow is null || _displayedMapNormalizedName is null)
        {
            return;
        }

        var markers = ObjectiveMarkerFactory.BuildForMap(_allTasks, _displayedMapNormalizedName);
        _mapWindow.SetObjectiveMarkers(markers);
        _mapWindow.SetQuests(_allTasks, _raidKitRepository.Load(_allTasksMode));
    }

    // Fires when the user picks a map from MapWindow's own dropdown
    // (including switching back to "Follow current raid", signaled by a
    // null normalizedName) - keeps marker filtering in sync with whatever
    // map is actually on screen, and re-asserts the live raid map when the
    // user un-overrides.
    private void OnMapWindowSelectionChanged(object? sender, string? normalizedName)
    {
        Dispatcher.Invoke(() =>
        {
            if (normalizedName is null)
            {
                _displayedMapNormalizedName = _currentMapNormalizedName;
                if (_currentMapNormalizedName is not null)
                {
                    _ = _mapWindow?.SetCurrentMapAsync(_currentMapNormalizedName);
                }
            }
            else
            {
                _displayedMapNormalizedName = normalizedName;
            }

            UpdateObjectiveMarkers();
        });
    }

    private void AttachPositionWatcherHandlers()
    {
        _positionWatcher.PositionUpdated += (_, position) => Dispatcher.Invoke(() =>
        {
            PositionText.Text = $"Position: {position.X:F1}, {position.Y:F1}, {position.Z:F1} (yaw {position.YawDegrees:F0}°)";
            ChooseScreenshotsFolderButton.Visibility = Visibility.Collapsed;
            ShowMapWindow();
            _mapWindow?.UpdatePosition(position);
        });

        _positionWatcher.FolderFound += (_, _) => Dispatcher.Invoke(() =>
        {
            PositionText.Text = "Position: waiting for a screenshot...";
            ChooseScreenshotsFolderButton.Visibility = Visibility.Collapsed;
        });

        // A screenshot arrived but its filename didn't match the expected
        // "<date>[<time>]_<x, y, z>_<qx, qy, qz, qw> (n).png" pattern -
        // most likely a different EFT build/locale writing a slightly
        // different format. Surfacing the raw name (rather than staying
        // silent) turns "position never updates" from a mystery into
        // something diagnosable.
        _positionWatcher.UnparseableScreenshot += (_, filename) => Dispatcher.Invoke(() =>
            PositionText.Text = $"Position: couldn't read '{filename}'");
    }

    private void StartPositionWatcher()
    {
        AttachPositionWatcherHandlers();

        // The screenshots folder only exists after the player has taken at
        // least one in-game screenshot, so a missing folder on first launch
        // is normal, not an error - keep retrying in the background rather
        // than giving up, since the app is commonly opened before that
        // first screenshot is taken.
        if (!_positionWatcher.StartWithRetry(_settings.ScreenshotsFolder))
        {
            PositionText.Text = "Position: screenshots folder not found";
            ChooseScreenshotsFolderButton.Visibility = Visibility.Visible;
        }
    }

    private void OnChooseScreenshotsFolderClick(object sender, RoutedEventArgs e)
    {
        var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Select your Escape From Tarkov Screenshots folder",
            UseDescriptionForTitle = true,
        };

        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
        {
            return;
        }

        _settings.SetScreenshotsFolder(dialog.SelectedPath);
        _positionWatcher.Dispose();
        _positionWatcher = new ScreenshotPositionWatcher();
        AttachPositionWatcherHandlers();

        if (_positionWatcher.StartWithRetry(dialog.SelectedPath))
        {
            PositionText.Text = "Position: waiting for a screenshot...";
            ChooseScreenshotsFolderButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            PositionText.Text = "Position: screenshots folder not found";
        }
    }

    private void StartLogWatcher()
    {
        // Fires whenever the game's own "Session mode: ..." line changes
        // mode (verified against a real log: this fires per matchmaking
        // attempt, well before a raid's own map/mode lines, and again if
        // the player backs out to the menu and queues a different mode) -
        // reloads quest data for the new mode's separate tarkov.dev dataset
        // and separate local progress files. Skips the reload if the mode
        // didn't actually change (GameLogWatcher already dedupes identical
        // consecutive modes, but this handler doesn't rely on that).
        _logWatcher.GameModeChanged += (_, e) => Dispatcher.Invoke(async () =>
        {
            if (_currentGameMode == e.Mode)
            {
                return;
            }

            _currentGameMode = e.Mode;
            await ReloadForCurrentCharacterAsync();
        });

        _logWatcher.MapLoading += (_, e) => Dispatcher.Invoke(() =>
            RaidStatusText.Text = $"Loading map: {e.ScenePath}");

        _logWatcher.MapLoaded += (_, e) => Dispatcher.Invoke(() =>
        {
            var normalizedName = e.MapNameId is not null ? MapNameResolver.ToNormalizedName(e.MapNameId) : null;
            var mapName = normalizedName is not null ? MapNames.Display(normalizedName) : e.MapNameId ?? "unknown";
            RaidStatusText.Text = $"Map: {mapName} ({(e.IsOnline ? "online" : "offline")})";
            _currentMapNormalizedName = normalizedName;
            _currentMapVariantName = e.MapNameId is not null ? MapNameResolver.ToVariantName(e.MapNameId) : null;
            _raidClock = null;
            _mapWindow?.ForgetPosition();
            _mapWindow?.SetRaid(_currentMapVariantName, _raidClock);
            if (normalizedName is not null)
            {
                _ = _mapWindow?.SetCurrentMapAsync(normalizedName);

                // Only follow into marker-filtering too if the user hasn't
                // pinned the dropdown to a different map - mirrors
                // SetCurrentMapAsync's own override guard above, which
                // already silently ignored that call in the pinned case.
                if (_mapWindow is null || _mapWindow.IsFollowingRaid)
                {
                    _displayedMapNormalizedName = normalizedName;
                }

                RefreshRaidPlan(selectMap: normalizedName);
            }

            UpdateObjectiveMarkers();
        });

        _logWatcher.RaidStarting += (_, _) => Dispatcher.Invoke(() =>
            RaidStatusText.Text = "Raid starting...");

        _logWatcher.RaidStarted += (_, e) => Dispatcher.Invoke(() =>
        {
            _raidClock = new RaidClock(DateTime.Now, e.IsScav);
            _mapWindow?.SetRaid(_currentMapVariantName, _raidClock);
            RaidStatusText.Text = "In raid";
            _isInRaid = true;
        });

        _logWatcher.RaidExited += (_, _) => Dispatcher.Invoke(() =>
        {
            RaidStatusText.Text = "Raid ended";
            if (_raidClock?.IsScav != true)
            {
                _raidKitRepository.ForgetItems(_currentGameMode);
            }
            _raidClock = null;
            _mapWindow?.SetRaid(_currentMapVariantName, _raidClock);
            OnRaidEnded();
            UpdateObjectiveMarkers();
        });

        // Bootstrap quest state from every retained past session before
        // live-tailing begins - EFT has no separate save file for quest
        // progress, so this is the only way to recover quests accepted
        // before this app was ever running. A temporary collector batches
        // the (potentially hundreds of) historical events into one write
        // via QuestRepository.SyncWithLogs, instead of the live
        // per-event handler's one-file-read-write-per-call cost.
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
            _raidKitRepository.StartNewCharacter(created.Mode, created.Time);
        }

        // Start on the character the player used last rather than always
        // loading PvP first and switching once the live logs are read.
        _currentGameMode = _logWatcher.LastReplayedGameMode ?? GameMode.Regular;
        ShowCharacter();

        _logWatcher.TaskStatusChanged += (_, e) => Dispatcher.Invoke(() => OnTaskStatusChanged(e));

        // A wipe or new season while the app is open.
        _logWatcher.CharacterCreated += (_, e) => Dispatcher.Invoke(async () =>
        {
            var isNew = _repository.StartNewCharacter(e.Mode, e.Time);
            isNew |= _hideoutRepository.StartNewCharacter(e.Mode, e.Time);
            isNew |= _characterRepository.StartNewCharacter(e.Mode, e.Time);
            isNew |= _raidKitRepository.StartNewCharacter(e.Mode, e.Time);
            if (isNew && e.Mode == _currentGameMode)
            {
                await ReloadForCurrentCharacterAsync();
            }
        });

        // EFT may not be installed on this machine, or the player has never
        // launched it (no session log folder exists yet) - both are normal,
        // expected conditions, not errors. The watcher keeps checking, so
        // tracking starts by itself once EFT is launched.
        if (!_logWatcher.Start())
        {
            RaidStatusText.Text = "Raid tracking: waiting for EFT to start";
        }
    }

    private void OnTaskStatusChanged(TaskStatusChangedEventArgs e)
    {
        // Only touch the on-screen task if this event belongs to the same
        // mode - the same quest ID exists in both.
        var task = e.Mode == _allTasksMode ? _allTasks.FirstOrDefault(t => t.Id == e.TaskId) : null;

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

    private async Task ReloadForCurrentCharacterAsync()
    {
        ShowCharacter();
        ForgetQuestPopups();
        _mapWindow?.SetGameMode(_currentGameMode);
        await Task.WhenAll(
            LoadTasksAsync(forceRefresh: false),
            LoadHideoutAsync(forceRefresh: false),
            ReloadItemPricesIfModeChangedAsync());
    }

    private static string ModeName(GameMode mode) => mode switch
    {
        GameMode.Pve => "PvE",
        GameMode.PvpSeason => "PvP Season",
        _ => "PvP",
    };

    private async Task LoadTasksAsync(bool forceRefresh)
    {
        StatusText.Text = "Loading quests...";
        RefreshButton.IsEnabled = false;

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

            var missingCount = _repository.CountActiveIdsMissingFrom(_allTasks, _allTasksMode);
            var activeCount = _allTasks.Count(t => t.IsActive && !t.IsComplete);
            StatusText.Text = $"{ModeName(mode)}: {activeCount} active, {_allTasks.Count} quests loaded" +
                (missingCount > 0 ? $" ({missingCount} more active but not in tarkov.dev's data)" : string.Empty);

            _isLoaded = true;
            OnProgressChanged();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Failed to load quests: {ex.Message}";
        }
        finally
        {
            RefreshButton.IsEnabled = true;
        }
    }

    // Runs once per launch, well after the window is already usable -
    // failure here (network down, GitHub unreachable, no releases yet)
    // must never block or interrupt normal startup, which is why
    // UpdateChecker itself swallows all of that and just returns null.
    private async Task CheckForUpdatesAsync()
    {
        var currentVersion = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);
        var update = await _updateChecker.CheckForUpdateAsync(currentVersion);
        if (update is null)
        {
            return;
        }

        _pendingUpdate = update;
        UpdateBannerText.Text = $"Version {update.Version} is available (you have {currentVersion}).";
        UpdateBanner.Visibility = Visibility.Visible;
        UpdateProgressText.Text = "Downloading...";

        try
        {
            var zipPath = Path.Combine(Path.GetTempPath(), $"TarkovHelperUpdate_{update.Version}.zip");
            await _updateChecker.DownloadUpdateZipAsync(update.ZipDownloadUrl, zipPath);
            _pendingUpdateZipPath = zipPath;

            UpdateProgressText.Text = "";
            UpdateRestartButton.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            // Downloaded update isn't usable - fall back to pointing the
            // user at the release page rather than leaving a broken
            // "Restart to update" button that would fail silently.
            UpdateProgressText.Text = $"Download failed: {ex.Message}";
            UpdateBannerText.Text = $"Version {update.Version} is available - see {update.ReleaseUrl}";
        }
    }

    private void OnUpdateRestartClick(object sender, RoutedEventArgs e)
    {
        if (_pendingUpdateZipPath is null)
        {
            return;
        }

        // The published app is a flat self-contained folder (see
        // RELEASING.md) - AppContext.BaseDirectory is that folder for both
        // `dotnet run` (bin\Debug\...) and the real published exe, and
        // ApplyUpdateAndRestart never returns on success (Environment.Exit).
        var installDir = AppContext.BaseDirectory;
        _selfUpdater.ApplyUpdateAndRestart(_pendingUpdateZipPath, installDir, "TarkovHelper.App.exe");
    }

    // Order matches QuestViewComboBox's items.
    private enum QuestView
    {
        Active,
        CanStart,
        All,
    }

    private void ApplyFilter()
    {
        if (!_isLoaded)
        {
            return;
        }

        var searchText = SearchBox.Text?.Trim() ?? string.Empty;
        var view = (QuestView)QuestViewComboBox.SelectedIndex;
        var hideComplete = HideCompleteCheckBox.IsChecked == true;
        var itemLookupMode = ItemLookupModeCheckBox.IsChecked == true;

        // The banner (and the ID-based lookup below) reflect one specific
        // hotkey-matched item - once the user turns off item-lookup mode
        // or edits the search text away from that exact item, both go
        // stale: the banner is hidden, and _itemLookupItemId is cleared so
        // a hand-typed query falls back to text search instead of
        // (incorrectly) keeping the old hotkey match's item ID.
        var matchesHotkeyResult = itemLookupMode && string.Equals(searchText, ItemLookupResultName.Text, StringComparison.OrdinalIgnoreCase);
        if (!matchesHotkeyResult)
        {
            ItemLookupResultBanner.Visibility = Visibility.Collapsed;
            _itemLookupItemId = null;
        }

        IEnumerable<QuestTask> filtered;

        if (itemLookupMode && _itemLookupItemId is not null)
        {
            // Reliable exact-ID match (from the hover-lookup hotkey) -
            // covers every incomplete quest including ones not yet active,
            // and doesn't depend on the item name appearing verbatim
            // (same form/plurality) inside an objective's description text.
            filtered = ItemLookup.FindTasksNeedingItemId(_allTasks, _itemLookupItemId);
        }
        else if (itemLookupMode)
        {
            filtered = ItemLookup.FindTasksReferencingItem(_allTasks, searchText);
        }
        else
        {
            filtered = _allTasks;
            if (!string.IsNullOrEmpty(searchText))
            {
                filtered = filtered.Where(t => t.Name.Contains(searchText, StringComparison.OrdinalIgnoreCase));
            }
        }

        if (hideComplete)
        {
            filtered = filtered.Where(t => !t.IsComplete);
        }

        filtered = view switch
        {
            QuestView.Active => filtered.Where(t => t.IsActive),
            QuestView.CanStart => filtered.Where(t => QuestAvailability.CanStart(t, _tasksById, _character)),
            _ => filtered.Where(t => QuestAvailability.IsForFaction(t, _character)),
        };

        var items = filtered
            .OrderBy(t => t.MinPlayerLevel ?? 0)
            .ThenBy(t => t.Name)
            .Select(t => new QuestListItem(t))
            .ToList();

        foreach (var item in items)
        {
            item.PropertyChanged += OnQuestItemChanged;
        }

        // The rows are rebuilt every time, so carry the selection (and with
        // it the details panel) over by quest.
        var selectedId = (QuestGrid.SelectedItem as QuestListItem)?.Task.Id;
        QuestGrid.ItemsSource = items;
        QuestGrid.SelectedItem = selectedId is not null ? items.Find(i => i.Task.Id == selectedId) : null;
        CountText.Text = $"Showing {items.Count} of {_allTasks.Count} quests. Click one for details.";
        if (view == QuestView.CanStart)
        {
            var hidden = _allTasks.Count(t =>
                t.HasHiddenRequirement && QuestAvailability.MeetsKnownRequirements(t, _tasksById, _character));
            CountText.Text += $" {hidden} more might be open too: Tarkov checks something for them that isn't published. " +
                "The trader's own list in game is the final word.";
        }
    }

    private void OnQuestItemChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is not QuestListItem item || e.PropertyName != nameof(QuestListItem.IsComplete))
        {
            return;
        }

        if (item.Task.Id is not null)
        {
            _repository.SetTaskComplete(item.Task.Id, item.IsComplete, _allTasksMode);

            // The repository does the same with the saved copy.
            item.Task.IsActive &= !item.IsComplete;
        }

        // Completing a task can unlock others and frees up its items, so
        // everything derived from progress is recomputed.
        OnProgressChanged();
    }

    private void OnFilterChanged(object sender, RoutedEventArgs e) => ApplyFilter();

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await LoadTasksAsync(forceRefresh: true);

    private void OnAlwaysOnTopChanged(object sender, RoutedEventArgs e) =>
        Topmost = AlwaysOnTopCheckBox.IsChecked == true;
}
