using System.Text.Json;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// Facts about the player's character that EFT doesn't write to its logs, so
// they have to be entered by hand.
public class PlayerCharacter
{
    // Null means not entered, in which case nothing is filtered by level.
    public int? Level { get; set; }

    // "BEAR", "USEC", or null if not entered.
    public string? Faction { get; set; }

    // Loyalty level with each trader, by name.
    public Dictionary<string, int> TraderLevels { get; set; } = new();

    // One level for all of them, from before they were set one by one. Still
    // counts for any that haven't been.
    public int TraderLevel { get; set; } = 1;

    public int LevelWith(string traderName) => TraderLevels.GetValueOrDefault(traderName, TraderLevel);
}

public class PlayerCharacterRepository
{
    private readonly string _appDataFolder;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public PlayerCharacterRepository(string appDataFolder)
    {
        _appDataFolder = appDataFolder;
        Directory.CreateDirectory(appDataFolder);
    }

    private string FilePath(GameMode mode) => Path.Combine(_appDataFolder, $"character{ModeFiles.Suffix(mode)}.json");

    public PlayerCharacter Load(GameMode mode)
    {
        try
        {
            return File.Exists(FilePath(mode))
                ? JsonSerializer.Deserialize<PlayerCharacter>(File.ReadAllText(FilePath(mode))) ?? new()
                : new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    public void Save(PlayerCharacter character, GameMode mode) =>
        File.WriteAllText(FilePath(mode), JsonSerializer.Serialize(character, JsonOptions));

    public bool StartNewCharacter(GameMode mode, DateTime createdAt) =>
        ModeFiles.ClearIfOlderThan(FilePath(mode), createdAt);
}
