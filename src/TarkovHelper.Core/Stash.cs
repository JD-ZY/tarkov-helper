using System.Text.Json;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

public class StashCount
{
    public int Have { get; set; }

    // How many the keep list asked for when this was last looked at.
    public int Needed { get; set; }
}

// How many the player has of the things on the keep list, and which keys. They
// enter it themselves: the game doesn't write it down anywhere.
public class Stash
{
    public Dictionary<string, StashCount> Items { get; set; } = new();

    public int CountOf(string? itemId) => itemId is not null && Items.TryGetValue(itemId, out var count) ? count.Have : 0;

    // Of a choice of keys, any one will do.
    public bool HasAny(IEnumerable<Item> choice) => choice.Any(i => CountOf(i.Id) > 0);

    // For a choice of items, all of them together.
    public int CountFor(KeepListEntry entry) => entry.Items.Sum(i => CountOf(i.Id));

    // Whether the player has everything a quest will take from them. False if
    // it doesn't take anything.
    public bool HasItemsFor(QuestTask task) =>
        !task.IsComplete && Items.Count > 0 && KeepList.ItemsUsedUp(task) is { Count: > 0 } uses &&
        uses.TrueForAll(u => u.Items.Sum(i => CountOf(i.Id)) >= u.Count);

    public void Set(string itemId, int have, IReadOnlyCollection<KeepListEntry> keepList)
    {
        if (have <= 0)
        {
            Items.Remove(itemId);
        }
        else
        {
            Items[itemId] = new StashCount { Have = have, Needed = NeededOf(itemId, keepList) };
        }
    }

    // When the keep list asks for fewer than it did, a quest or hideout level
    // was finished, and the items for it are gone. True if anything changed.
    public bool TakeWhatWasHandedIn(IReadOnlyCollection<KeepListEntry> keepList)
    {
        var isChanged = false;
        foreach (var (itemId, count) in Items.ToList())
        {
            var needed = NeededOf(itemId, keepList);
            if (needed == count.Needed)
            {
                continue;
            }

            Set(itemId, count.Have - Math.Max(0, count.Needed - needed), keepList);
            isChanged = true;
        }
        return isChanged;
    }

    // For when the list changed without anything being handed in, such as
    // when the player says which side they're on.
    public void KeepAllFor(IReadOnlyCollection<KeepListEntry> keepList)
    {
        foreach (var (itemId, count) in Items)
        {
            count.Needed = NeededOf(itemId, keepList);
        }
    }

    private static int NeededOf(string itemId, IEnumerable<KeepListEntry> keepList) =>
        keepList.Where(e => e.Items.Exists(i => i.Id == itemId)).Sum(e => e.Count);
}

public class StashRepository
{
    private readonly string _appDataFolder;

    public StashRepository(string appDataFolder) => _appDataFolder = appDataFolder;

    private string FilePath(GameMode mode) => Path.Combine(_appDataFolder, $"stash{ModeFiles.Suffix(mode)}.json");

    public Stash Load(GameMode mode)
    {
        try
        {
            return File.Exists(FilePath(mode)) ? JsonSerializer.Deserialize<Stash>(File.ReadAllText(FilePath(mode))) ?? new() : new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    public void Save(Stash stash, GameMode mode) => File.WriteAllText(FilePath(mode), JsonSerializer.Serialize(stash));

    public bool StartNewCharacter(GameMode mode, DateTime createdAt) => ModeFiles.ClearIfOlderThan(FilePath(mode), createdAt);
}
