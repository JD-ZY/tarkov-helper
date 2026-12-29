using System.Diagnostics;
using System.IO;
using System.Windows;
using TarkovHelper.Core;

namespace TarkovHelper.App;

// The settings page, the keys that work while the game is in front, updates
// and the first-time guide.
public partial class MainWindow
{
    private GlobalInputHook? _inputHook;
    private DxgiScreenCapture? _screenCapture;
    private bool _isShowingSettings;

    // These ship next to the app.
    private static string TessdataPath => Path.Combine(AppContext.BaseDirectory, "tessdata");
    private static string IconsPath => Path.Combine(AppContext.BaseDirectory, "icons");

    private static Version AppVersion => System.Reflection.Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);

    private static readonly double[] TextScales = { 0.9, 1, 1.15, 1.3, 1.5 };

    private void ShowSettings()
    {
        _isShowingSettings = true;
        var display = _settings.Display;
        QuestPopupsCheckBox.IsChecked = _settings.ReadQuestPopups;
        ExtractListCheckBox.IsChecked = _settings.ReadExtractList;
        CardCheckBox.IsChecked = display.ShowCardInGame;
        BriefingCheckBox.IsChecked = display.ShowBriefing;
        BringMapComboBox.SelectedIndex = (int)display.BringMapToFront;
        OverlayCheckBox.IsChecked = display.IsOverlayOn;
        OverlaySizeSlider.Value = display.OverlaySize;
        OverlaySeeThroughSlider.Value = 1 - display.OverlayOpacity;
        OverlayRangeSlider.Value = display.OverlayRange;
        OverlayPlaceComboBox.SelectedIndex = (int)display.OverlayPlace;
        AlwaysOnTopCheckBox.IsChecked = display.AlwaysOnTop;
        MapWindowCheckBox.IsChecked = display.IsMapInOwnWindow;
        TextScaleComboBox.SelectedIndex = Math.Max(0, Array.FindLastIndex(TextScales, s => s <= display.TextScale));
        ApplyTextScale();
        PositionText.Text = "Not looking for screenshots";
        AboutText.Text = $"Tarkov Helper {AppVersion.ToString(3)}. A free, unofficial app made by a player. It isn't made or approved by Battlestate Games. " +
            "Game data, prices and maps come from tarkov.dev.";
        ShowOverlayNumbers();
        ShowHotkeys();
        Topmost = display.AlwaysOnTop;
        _isShowingSettings = false;
    }

    private void OnDisplaySettingChanged(object sender, RoutedEventArgs e)
    {
        // Also raised while the window is being built.
        if (_isShowingSettings || !IsLoaded)
        {
            return;
        }

        var display = _settings.Display;
        display.ShowCardInGame = CardCheckBox.IsChecked == true;
        display.ShowBriefing = BriefingCheckBox.IsChecked == true;
        display.BringMapToFront = (MapInFront)BringMapComboBox.SelectedIndex;
        display.IsOverlayOn = OverlayCheckBox.IsChecked == true;
        display.OverlaySize = OverlaySizeSlider.Value;
        display.OverlayOpacity = 1 - OverlaySeeThroughSlider.Value;
        display.OverlayRange = OverlayRangeSlider.Value;
        display.OverlayPlace = (OverlayPlace)OverlayPlaceComboBox.SelectedIndex;
        display.AlwaysOnTop = AlwaysOnTopCheckBox.IsChecked == true;
        _settings.Save();

        ShowOverlayNumbers();
        Topmost = display.AlwaysOnTop;
        if (_mapWindow is not null)
        {
            _mapWindow.Topmost = display.AlwaysOnTop;
        }
        UpdateOverlay();
    }

    private void OnTextScaleChanged(object sender, RoutedEventArgs e)
    {
        if (_isShowingSettings || !IsLoaded)
        {
            return;
        }

        _settings.Display.TextScale = TextScales[TextScaleComboBox.SelectedIndex];
        _settings.Save();
        ApplyTextScale();
    }

    private void ApplyTextScale()
    {
        SetScale(_settings.Display.TextScale);
        _mapWindow?.SetScale(_settings.Display.TextScale);
        FitMapToScale();
    }

    private void FitMapToScale() => _map.SetTextScale((_mapWindow ?? this).Scale);

    private void ShowOverlayNumbers()
    {
        OverlaySizeText.Text = $"{_settings.Display.OverlaySize:0}";
        OverlayOpacityText.Text = $"{(1 - _settings.Display.OverlayOpacity) * 100:0}%";
        OverlayRangeText.Text = $"{_settings.Display.OverlayRange:0} m";
    }

    // Keys

    private void StartHotkeys()
    {
        try
        {
            _screenCapture = new DxgiScreenCapture();
            _hoverLookup = new ItemHoverLookup(TessdataPath, IconsPath, Path.Combine(_appDataFolder, "diagnostics"), _screenCapture);

            _inputHook = new GlobalInputHook();
            _inputHook.Binding = ParseSavedBinding(_settings.ItemLookupBinding) ?? _inputHook.Binding;
            _inputHook.QuestScreenBinding = ParseSavedBinding(_settings.QuestScreenBinding) ?? _inputHook.QuestScreenBinding;
            _inputHook.OverlayBinding = ParseSavedBinding(_settings.OverlayBinding) ?? _inputHook.OverlayBinding;

            _inputHook.RaidCardBinding = ParseSavedBinding(_settings.RaidCardBinding) ?? _inputHook.RaidCardBinding;

            _inputHook.TriggerActivated += async (_, _) => await LookUpItemAsync();
            _inputHook.QuestScreenActivated += async (_, _) => await ReadQuestScreenAsync();
            _inputHook.OverlayActivated += (_, _) => OnGameKeyPressed(ToggleOverlay);
            _inputHook.RaidCardActivated += (_, _) => OnGameKeyPressed(ToggleRaidCard);
            StartQuestScreen();

            if (!_inputHook.IsInstalled)
            {
                ShowQuestMessage("The keys for looking up items and reading quests don't work: Windows wouldn't let the app listen for them. Try restarting it.");
            }
        }
        catch (Exception ex)
        {
            // Something like a missing file or driver shouldn't take down the
            // rest of the app.
            AppLog.Write("Starting the keys and screen reading", ex);
            ShowQuestMessage($"Looking up items and reading Tarkov's screen isn't working: {ex.Message}");
        }

        ShowHotkeys();
        UpdateOverlay();
    }

    private DateTime _gameKeyAt;

    private void OnGameKeyPressed(Action action)
    {
        // A held key repeats.
        var isRepeat = DateTime.Now - _gameKeyAt < TimeSpan.FromMilliseconds(600);
        _gameKeyAt = DateTime.Now;

        // Home and Insert are also used for typing in other programs.
        if (!isRepeat && WindowTools.FindGameInFront() is not null)
        {
            action();
        }
    }

    private static InputBinding? ParseSavedBinding((string Kind, int KeyCode, string MouseButton, string Modifier)? saved)
    {
        if (saved is not { } binding)
        {
            return null;
        }

        var kind = Enum.TryParse<InputKind>(binding.Kind, out var parsedKind) ? parsedKind : InputKind.MouseButton;
        var mouseButton = Enum.TryParse<MouseButton>(binding.MouseButton, out var parsedButton) ? parsedButton : MouseButton.Left;
        var modifier = Enum.TryParse<ModifierKey>(binding.Modifier, out var parsedModifier) ? parsedModifier : ModifierKey.Alt;
        return new InputBinding(kind, binding.KeyCode, mouseButton, modifier);
    }

    private void ShowHotkeys()
    {
        var item = _inputHook?.Binding ?? InputBinding.Default;
        var quest = _inputHook?.QuestScreenBinding ?? InputBinding.QuestScreenDefault;
        ItemLookupHotkeyButton.Content = item.ToString();
        QuestScreenHotkeyButton.Content = quest.ToString();
        OverlayHotkeyButton.Content = (_inputHook?.OverlayBinding ?? InputBinding.OverlayDefault).ToString();
        RaidCardHotkeyButton.Content = (_inputHook?.RaidCardBinding ?? InputBinding.RaidCardDefault).ToString();
        GuideItemText.Text = $"Point at an item in Tarkov and press {item}. It checks your quests and hideout, and shows what the item is worth.";
        GuideQuestText.Text = $"Open a quest in Tarkov and press {quest}, and the app ticks off what you've done. New quests are followed by themselves.";
    }

    private void OnChangeItemLookupHotkeyClick(object sender, RoutedEventArgs e) => ChangeHotkey(ItemLookupHotkeyButton, (hook, key) =>
    {
        hook.Binding = key;
        _settings.SetItemLookupBinding(key.Kind.ToString(), key.KeyCode, key.MouseButtonValue.ToString(), key.Modifier.ToString());
    });

    private void OnChangeQuestScreenHotkeyClick(object sender, RoutedEventArgs e) => ChangeHotkey(QuestScreenHotkeyButton, (hook, key) =>
    {
        hook.QuestScreenBinding = key;
        _settings.SetQuestScreenBinding(key.Kind.ToString(), key.KeyCode, key.MouseButtonValue.ToString(), key.Modifier.ToString());
    });

    private void OnChangeOverlayHotkeyClick(object sender, RoutedEventArgs e) => ChangeHotkey(OverlayHotkeyButton, (hook, key) =>
    {
        hook.OverlayBinding = key;
        _settings.SetOverlayBinding(key.Kind.ToString(), key.KeyCode, key.MouseButtonValue.ToString(), key.Modifier.ToString());
    });

    private void OnChangeRaidCardHotkeyClick(object sender, RoutedEventArgs e) => ChangeHotkey(RaidCardHotkeyButton, (hook, key) =>
    {
        hook.RaidCardBinding = key;
        _settings.SetRaidCardBinding(key.Kind.ToString(), key.KeyCode, key.MouseButtonValue.ToString(), key.Modifier.ToString());
    });

    // The next key or click becomes the new one.
    private void ChangeHotkey(System.Windows.Controls.Button button, Action<GlobalInputHook, InputBinding> save)
    {
        if (_inputHook is not { } hook)
        {
            return;
        }

        ShowHotkeys();
        button.Content = "Press a key or click...";
        hook.CaptureNextInput(key => Dispatcher.InvokeAsync(() =>
        {
            save(hook, key);
            ShowHotkeys();
        }));
    }

    // The rest of the page

    private async void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        RefreshButton.IsEnabled = false;
        RefreshStatusText.Text = "Getting the latest from tarkov.dev...";
        await LoadEverythingAsync(forceRefresh: true);
        await _map.ReloadAsync();
        RefreshStatusText.Text = $"Done at {DateTime.Now:t}. If something couldn't be loaded, its page says so and the last copy is still used.";
        RefreshButton.IsEnabled = true;
    }

    private void OnOpenDataFolderClick(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo(_appDataFolder) { UseShellExecute = true });

    private void OnSaveProgressClick(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"Tarkov Helper progress {DateTime.Now:yyyy-MM-dd}.zip",
            Filter = "Zip file|*.zip",
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            SaveWindowPlaces();
            ProgressCopy.Save(_appDataFolder, dialog.FileName);
            RefreshStatusText.Text = $"Saved to {dialog.FileName}";
        }
        catch (Exception ex)
        {
            AppLog.Write("Saving a copy of the progress", ex);
            RefreshStatusText.Text = $"Couldn't save it: {ex.Message}";
        }
    }

    // Before anything reads the files it replaces.
    private static bool LoadWaitingProgress(string appDataFolder)
    {
        try
        {
            return ProgressCopy.LoadWaiting(appDataFolder, DateTime.Now);
        }
        catch (Exception ex)
        {
            AppLog.Write("Loading a copy of the progress", ex);
            return false;
        }
    }

    private void OnLoadProgressClick(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Zip file|*.zip" };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            RefreshStatusText.Text = ProgressCopy.LoadAtNextStart(_appDataFolder, dialog.FileName)
                ? "Close the app and open it again to load it. What you have now is kept in the data folder."
                : "That isn't a copy made by Tarkov Helper.";
        }
        catch (Exception ex)
        {
            AppLog.Write("Loading a copy of the progress", ex);
            RefreshStatusText.Text = $"Couldn't load it: {ex.Message}";
        }
    }

    private void OnShowGuideClick(object sender, RoutedEventArgs e) => ShowGuide();

    private void ShowGuide()
    {
        GuidePanel.Visibility = Visibility.Visible;
        GuideDoneButton.Focus();
    }

    private void OnGuideDoneClick(object sender, RoutedEventArgs e)
    {
        GuidePanel.Visibility = Visibility.Collapsed;
        _settings.Display.HasSeenWelcome = true;
        _settings.Save();
    }

    // Updates

    private readonly UpdateChecker _updateChecker = new("JD-ZY", "tarkov-helper");
    private readonly SelfUpdater _selfUpdater = new();
    private UpdateInfo? _update;
    private string? _unpackedUpdate;

    // Failing to check (no internet, GitHub down) counts as no update.
    private async Task CheckForUpdatesAsync()
    {
        if (_update is not null || await _updateChecker.CheckForUpdateAsync(AppVersion) is not { } update)
        {
            return;
        }

        _update = update;
        var name = $"Version {update.Version} is available.";
        UpdateBannerText.Text = $"{name} Downloading...";
        UpdateProgressBar.Visibility = Visibility.Visible;
        UpdateBanner.Visibility = Visibility.Visible;
        try
        {
            var zipPath = Path.Combine(Path.GetTempPath(), $"TarkovHelperUpdate_{update.Version}.zip");
            await _updateChecker.DownloadUpdateZipAsync(update, zipPath, new Progress<double>(p => UpdateProgressBar.Value = p));
            UpdateBannerText.Text = $"{name} Getting it ready...";
            _unpackedUpdate = await Task.Run(() => SelfUpdater.Unpack(zipPath, "TarkovHelper.App.exe"));
            UpdateBannerText.Text = $"{name} It takes a few seconds, and your progress and settings stay as they are.";
            UpdateRestartButton.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            AppLog.Write("Downloading an update", ex);
            UpdateBannerText.Text = $"{name} It couldn't be downloaded, so get it from the release page or try again later.";
            UpdateNotesButton.Content = "Release page";
            _update = null;
            _failedUpdateUrl = update.ReleaseUrl;
        }
        finally
        {
            UpdateProgressBar.Visibility = Visibility.Collapsed;
        }
    }

    private string? _failedUpdateUrl;

    private void OnUpdateNotesClick(object sender, RoutedEventArgs e) => OpenWebPage(_update?.ReleaseUrl ?? _failedUpdateUrl);

    private void OnUpdateRestartClick(object sender, RoutedEventArgs e)
    {
        if (_unpackedUpdate is null)
        {
            return;
        }

        SaveWindowPlaces();
        try
        {
            // Doesn't return if it works.
            _selfUpdater.ApplyUpdateAndRestart(_unpackedUpdate, AppContext.BaseDirectory, "TarkovHelper.App.exe");
        }
        catch (Exception ex)
        {
            AppLog.Write("Installing an update", ex);
            UpdateBannerText.Text = $"The update couldn't be installed: {ex.Message}";
        }
    }

    private async void OnCheckUpdateClick(object sender, RoutedEventArgs e)
    {
        CheckUpdateButton.IsEnabled = false;
        RefreshStatusText.Text = "Checking...";
        await CheckForUpdatesAsync();
        RefreshStatusText.Text = _update is null && _failedUpdateUrl is null ? $"No newer version found. You have {AppVersion.ToString(3)}." : string.Empty;
        CheckUpdateButton.IsEnabled = true;
    }
}
