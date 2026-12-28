using System.Text.Json;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// What the player says they have on them for quests: the ids of RouteNeeds.
public class RaidKitRepository
{
    private readonly string _appDataFolder;

    public RaidKitRepository(string appDataFolder)
    {
        _appDataFolder = appDataFolder;
        Directory.CreateDirectory(appDataFolder);
    }

    private string FilePath(GameMode mode) => Path.Combine(_appDataFolder, $"raid-kit{ModeFiles.Suffix(mode)}.json");

    private class SavedKit
    {
        public HashSet<string> Carried { get; set; } = new();
    }

    public HashSet<string> Load(GameMode mode)
    {
        try
        {
            return File.Exists(FilePath(mode))
                ? JsonSerializer.Deserialize<SavedKit>(File.ReadAllText(FilePath(mode)))?.Carried ?? new()
                : new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    public HashSet<string> SetCarried(string needId, bool isCarried, GameMode mode)
    {
        var kit = Load(mode);
        if (isCarried ? kit.Add(needId) : kit.Remove(needId))
        {
            Save(kit, mode);
        }
        return kit;
    }

    // After a raid the items have been used or may be lost. Keys are usually
    // kept in the secure container, so those stay.
    public HashSet<string> ForgetItems(GameMode mode)
    {
        var kit = Load(mode);
        if (kit.RemoveWhere(id => !id.StartsWith("key:", StringComparison.Ordinal)) > 0)
        {
            Save(kit, mode);
        }
        return kit;
    }

    private void Save(HashSet<string> kit, GameMode mode) =>
        File.WriteAllText(FilePath(mode), JsonSerializer.Serialize(new SavedKit { Carried = kit }));

    public bool StartNewCharacter(GameMode mode, DateTime createdAt) =>
        ModeFiles.ClearIfOlderThan(FilePath(mode), createdAt);
}
