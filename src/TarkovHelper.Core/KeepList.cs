using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// One thing worth keeping: a single item, or a choice of items when a quest
// accepts any of several.
public class KeepListEntry
{
    public required List<Item> Items { get; init; }

    // Total still needed, and how many of those must be found in raid.
    public int Count { get; set; }
    public int FoundInRaidCount { get; set; }

    public List<string> Quests { get; } = new();
    public List<string> Hideout { get; } = new();

    public string Name => Items.Count == 1
        ? Items[0].Name
        : "Any of: " + string.Join(" / ", Items.Take(4).Select(i => i.Name)) +
          (Items.Count > 4 ? $" (+{Items.Count - 4} more)" : string.Empty);
}

// Everything the player's remaining quests and hideout upgrades will use up,
// so they know what not to sell.
//
// Steps known to be done no longer count. Handing in part of what a step asks
// for isn't tracked, so an unfinished step counts in full.
public static class KeepList
{
    public const string EuroId = "569668774bdc2da2298b4568";

    // Money is needed for the hideout, but it isn't loot to hang on to.
    private static readonly Dictionary<string, string> Currencies = new()
    {
        [EuroId] = "euros",
        ["5449016a4bdc2d6f028b456f"] = "roubles",
        ["5696686a4bdc2da3298b456a"] = "dollars",
    };

    public static bool IsCurrency(string? itemId) => CurrencyName(itemId) is not null;

    public static string? CurrencyName(string? itemId) => itemId is null ? null : Currencies.GetValueOrDefault(itemId);

    // onlySoon limits it to active quests, quests that can be started now,
    // and each hideout station's next level.
    public static List<KeepListEntry> Build(
        IReadOnlyCollection<QuestTask> tasks,
        IEnumerable<HideoutStation> stations,
        PlayerCharacter character,
        bool onlySoon)
    {
        if (character.Faction is not null)
        {
            return BuildForSide(tasks, stations, character, onlySoon, character.Faction);
        }

        // Some quests have a version for each side. The player only gets one of
        // them, so adding both up would double what they need.
        var allStations = stations.ToList();
        var entries = BuildForSide(tasks, allStations, character, onlySoon, "USEC").ToDictionary(e => KeyFor(e.Items));
        foreach (var bear in BuildForSide(tasks, allStations, character, onlySoon, "BEAR"))
        {
            var entry = GetEntry(entries, bear.Items);
            entry.Count = Math.Max(entry.Count, bear.Count);
            entry.FoundInRaidCount = Math.Max(entry.FoundInRaidCount, bear.FoundInRaidCount);
            entry.Quests.AddRange(bear.Quests.Except(entry.Quests).ToList());
            entry.Hideout.AddRange(bear.Hideout.Except(entry.Hideout).ToList());
        }
        return InOrder(entries.Values);
    }

    private static List<KeepListEntry> BuildForSide(
        IReadOnlyCollection<QuestTask> tasks,
        IEnumerable<HideoutStation> stations,
        PlayerCharacter character,
        bool onlySoon,
        string side)
    {
        var entries = new Dictionary<string, KeepListEntry>();
        var tasksById = QuestAvailability.IndexById(tasks);

        var wantedTasks = tasks
            .Where(t => !t.IsComplete && (t.FactionName is null or "Any" || t.FactionName == side) &&
                (!onlySoon || t.IsActive || QuestAvailability.CanStart(t, tasksById, character)))
            .ToList();

        foreach (var task in wantedTasks)
        {
            foreach (var (items, count, foundInRaid) in ItemsUsedUp(task))
            {
                if (items.Any(i => IsCurrency(i.Id)))
                {
                    continue;
                }

                var entry = GetEntry(entries, items);
                entry.Count += count;
                entry.FoundInRaidCount += foundInRaid ? count : 0;
                entry.Quests.Add($"{count}x {task.Name}");
            }
        }

        foreach (var station in stations)
        {
            foreach (var level in station.Levels)
            {
                if (level.Level <= station.CurrentLevel || (onlySoon && level.Level > station.CurrentLevel + 1))
                {
                    continue;
                }

                foreach (var requirement in level.ItemRequirements.Where(r => r.Item.Id is not null && !IsCurrency(r.Item.Id)))
                {
                    var entry = GetEntry(entries, new List<Item> { requirement.Item });
                    entry.Count += requirement.Count;
                    entry.FoundInRaidCount += requirement.FoundInRaid ? requirement.Count : 0;
                    entry.Hideout.Add($"{requirement.Count}x {station.Name} {level.Level}");
                }
            }
        }

        // A key isn't used up by opening a door, so one is enough however many
        // quests need it. Last, because a key that also has to be handed over
        // is already counted by then.
        foreach (var task in wantedTasks)
        {
            foreach (var keys in RequiredKeys(task))
            {
                var entry = GetEntry(entries, keys);
                entry.Count = Math.Max(entry.Count, 1);
                entry.Quests.Add($"{task.Name} (opens a door)");
            }
        }

        return InOrder(entries.Values);
    }

    private static List<KeepListEntry> InOrder(IEnumerable<KeepListEntry> entries) =>
        entries.OrderBy(e => e.Items.Count > 1).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();

    // The "keep or sell" answer for one item.
    public static string Describe(string itemId, IEnumerable<KeepListEntry> keepList)
    {
        if (IsCurrency(itemId))
        {
            return string.Empty;
        }

        var matches = keepList.Where(e => e.Items.Any(i => i.Id == itemId)).ToList();
        if (matches.Count == 0)
        {
            return "OK to sell: no remaining quest or hideout upgrade needs it";
        }

        var parts = new List<string>();
        if (matches.Find(e => e.Items.Count == 1) is { } exact)
        {
            parts.Add($"Keep {exact.Count}" +
                (exact.FoundInRaidCount > 0 ? $" ({exact.FoundInRaidCount} must be found in raid)" : string.Empty));
        }

        if (matches.Where(e => e.Items.Count > 1).ToList() is { Count: > 0 } choices)
        {
            parts.Add((parts.Count > 0 ? "also accepted for: " : "Worth keeping, accepted for: ") +
                string.Join(", ", choices.SelectMany(e => e.Quests).Distinct()));
        }

        return string.Join("; ", parts);
    }

    // The quests and hideout levels that need just this item. Describe says it
    // already for those that take one of several.
    public static List<string> UsesOf(string itemId, IEnumerable<KeepListEntry> keepList) =>
        keepList.Where(e => e.Items.Count == 1 && e.Items[0].Id == itemId)
            .SelectMany(e => e.Quests.Concat(e.Hideout))
            .Distinct()
            .ToList();

    internal static IEnumerable<List<Item>> RequiredKeys(QuestTask task) =>
        task.Objectives.Where(o => !o.IsComplete).SelectMany(o => o.RequiredKeys).Where(k => k.Count > 0).DistinctBy(KeyFor);

    // Items a quest takes from the player. "Find 3 X in raid" and "Hand over
    // 3 X" are separate objectives about the same 3 items, so a find
    // objective only counts when nothing else in the quest uses those items.
    // Optional ones are hints (e.g. "find the key"), not requirements, and
    // "sellItem" objectives accept nearly anything in the game.
    public static List<(List<Item> Items, int Count, bool FoundInRaid)> ItemsUsedUp(QuestTask task) =>
        ItemsPerObjective(task)
            .GroupBy(u => (KeyFor(u.Items), u.FoundInRaid))
            .Select(g => (g.First().Items, g.Sum(u => u.Count), g.Key.FoundInRaid))
            .ToList();

    private static IEnumerable<(List<Item> Items, int Count, bool FoundInRaid)> ItemsPerObjective(QuestTask task)
    {
        var objectives = task.Objectives.Where(o => !o.Optional).ToList();
        var finds = objectives.Where(o => o.Type == "findItem" && o.Items.Count > 0).ToList();
        var uses = objectives.Where(o => o.Type is "giveItem" or "plantItem" && o.Items.Count > 0).ToList();

        // Finished steps are only skipped here, after pairing, so that a
        // handed-in item doesn't come back as one still to be found.
        foreach (var use in uses.Where(u => !u.IsComplete))
        {
            var foundInRaid = use.FoundInRaid == true ||
                finds.Any(f => f.FoundInRaid == true && KeyFor(f.Items) == KeyFor(use.Items));
            yield return (use.Items, use.Count ?? 1, foundInRaid);
        }

        foreach (var find in finds.Where(f => !f.IsComplete && !uses.Any(u => u.Items.Any(i => f.Items.Any(j => j.Id == i.Id)))))
        {
            yield return (find.Items, find.Count ?? 1, find.FoundInRaid == true);
        }

        foreach (var mark in objectives.Where(o => !o.IsComplete && o.MarkerItem is not null))
        {
            yield return (new List<Item> { mark.MarkerItem! }, mark.Count ?? 1, false);
        }
    }

    private static string KeyFor(List<Item> items) => string.Join(',', items.Select(i => i.Id).Order(StringComparer.Ordinal));

    private static KeepListEntry GetEntry(Dictionary<string, KeepListEntry> entries, List<Item> items)
    {
        var key = KeyFor(items);
        if (!entries.TryGetValue(key, out var entry))
        {
            entries[key] = entry = new KeepListEntry { Items = items };
        }

        return entry;
    }
}
