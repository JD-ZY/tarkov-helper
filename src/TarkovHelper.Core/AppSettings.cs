using System.Text.Json;

namespace TarkovHelper.Core;

// Small persisted settings store for user-configurable overrides - e.g. a
// custom screenshots folder path for players whose Documents folder is
// redirected (OneDrive sync, moved to another drive) so the default
// %USERPROFILE%\Documents\Escape From Tarkov\Screenshots guess doesn't apply.
public class AppSettings
{
    private readonly string _filePath;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private class SettingsData
    {
        public string? ScreenshotsFolder { get; set; }

        // Item-lookup trigger keybind - persisted as its raw component
        // parts (not a serialized InputBinding struct directly) so this
        // Core-layer class doesn't need to reference the App-layer
        // InputBinding/InputKind/MouseButton/ModifierKey types at all.
        public string? ItemLookupInputKind { get; set; }
        public int? ItemLookupKeyCode { get; set; }
        public string? ItemLookupMouseButton { get; set; }
        public string? ItemLookupModifier { get; set; }

        // Same parts for the key that reads the quest screen.
        public string? QuestScreenInputKind { get; set; }
        public int? QuestScreenKeyCode { get; set; }
        public string? QuestScreenMouseButton { get; set; }
        public string? QuestScreenModifier { get; set; }

        public bool ReadQuestPopups { get; set; } = true;
        public bool ReadExtractList { get; set; } = true;

        // Same parts for the key that shows and hides the overlay.
        public string? OverlayInputKind { get; set; }
        public int? OverlayKeyCode { get; set; }
        public string? OverlayMouseButton { get; set; }
        public string? OverlayModifier { get; set; }

        public SavedKey? RaidCardKey { get; set; }

        public DisplaySettings Display { get; set; } = new();
    }

    private record SavedKey(string Kind, int KeyCode, string MouseButton, string Modifier);

    private SettingsData _data = new();

    public AppSettings(string appDataFolder)
    {
        Directory.CreateDirectory(appDataFolder);
        _filePath = Path.Combine(appDataFolder, "settings.json");
        Load();
    }

    public string? ScreenshotsFolder => _data.ScreenshotsFolder;

    public void SetScreenshotsFolder(string? folder)
    {
        _data.ScreenshotsFolder = folder;
        Save();
    }

    // Raw string/int accessors, not the App-layer InputBinding type itself -
    // keeps this Core project free of a dependency on TarkovHelper.App.
    // Returns null for any component that was never set (first run, or a
    // settings file from before this feature existed), letting the caller
    // fall back to its own default binding.
    public (string Kind, int KeyCode, string MouseButton, string Modifier)? ItemLookupBinding =>
        _data.ItemLookupInputKind is not null
            && _data.ItemLookupMouseButton is not null
            && _data.ItemLookupModifier is not null
            ? (_data.ItemLookupInputKind, _data.ItemLookupKeyCode ?? 0, _data.ItemLookupMouseButton, _data.ItemLookupModifier)
            : null;

    public void SetItemLookupBinding(string kind, int keyCode, string mouseButton, string modifier)
    {
        _data.ItemLookupInputKind = kind;
        _data.ItemLookupKeyCode = keyCode;
        _data.ItemLookupMouseButton = mouseButton;
        _data.ItemLookupModifier = modifier;
        Save();
    }

    public (string Kind, int KeyCode, string MouseButton, string Modifier)? QuestScreenBinding =>
        _data.QuestScreenInputKind is not null
            && _data.QuestScreenMouseButton is not null
            && _data.QuestScreenModifier is not null
            ? (_data.QuestScreenInputKind, _data.QuestScreenKeyCode ?? 0, _data.QuestScreenMouseButton, _data.QuestScreenModifier)
            : null;

    public void SetQuestScreenBinding(string kind, int keyCode, string mouseButton, string modifier)
    {
        _data.QuestScreenInputKind = kind;
        _data.QuestScreenKeyCode = keyCode;
        _data.QuestScreenMouseButton = mouseButton;
        _data.QuestScreenModifier = modifier;
        Save();
    }

    public (string Kind, int KeyCode, string MouseButton, string Modifier)? OverlayBinding =>
        _data.OverlayInputKind is not null && _data.OverlayMouseButton is not null && _data.OverlayModifier is not null
            ? (_data.OverlayInputKind, _data.OverlayKeyCode ?? 0, _data.OverlayMouseButton, _data.OverlayModifier)
            : null;

    public void SetOverlayBinding(string kind, int keyCode, string mouseButton, string modifier)
    {
        _data.OverlayInputKind = kind;
        _data.OverlayKeyCode = keyCode;
        _data.OverlayMouseButton = mouseButton;
        _data.OverlayModifier = modifier;
        Save();
    }

    // The key that shows what's left to do on the map.
    public (string Kind, int KeyCode, string MouseButton, string Modifier)? RaidCardBinding =>
        _data.RaidCardKey is { } key ? (key.Kind, key.KeyCode, key.MouseButton, key.Modifier) : null;

    public void SetRaidCardBinding(string kind, int keyCode, string mouseButton, string modifier)
    {
        _data.RaidCardKey = new SavedKey(kind, keyCode, mouseButton, modifier);
        Save();
    }

    // Change what you like, then call Save.
    public DisplaySettings Display => _data.Display;

    // Whether to watch for Tarkov's "Subtask completed" pop-ups.
    public bool ReadQuestPopups => _data.ReadQuestPopups;

    public void SetReadQuestPopups(bool value)
    {
        _data.ReadQuestPopups = value;
        Save();
    }

    // Whether to read which extracts are open from the game's own list.
    public bool ReadExtractList => _data.ReadExtractList;

    public void SetReadExtractList(bool value)
    {
        _data.ReadExtractList = value;
        Save();
    }

    private void Load()
    {
        if (!File.Exists(_filePath))
        {
            return;
        }

        try
        {
            var json = File.ReadAllText(_filePath);
            _data = JsonSerializer.Deserialize<SettingsData>(json, JsonOptions) ?? new SettingsData();
            _data.Display ??= new DisplaySettings();
        }
        catch (JsonException)
        {
            _data = new SettingsData();
        }
    }

    public void Save()
    {
        try
        {
            File.WriteAllText(_filePath, JsonSerializer.Serialize(_data, JsonOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Worth trying again on the next change, not worth stopping for.
            AppLog.Write("Couldn't save the settings", ex);
        }
    }
}
