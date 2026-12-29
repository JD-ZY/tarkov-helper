using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

public record RaidPlanQuest(QuestTask Quest, List<TaskObjective> Steps)
{
    public string Name => Quest.Name;
    public List<string> Objectives => Steps.Select(RaidPlanner.DescribeObjective).ToList();
}

// Something to bring, and the quests it's for.
public record RaidPlanNeed(string Name, List<string> Quests)
{
    // The first one, if any of several will do.
    public string? ItemId { get; init; }
    public string Label => $"{Name} ({string.Join(", ", Quests)})";
}

public class RaidPlan
{
    public List<RaidPlanQuest> Quests { get; } = new();

    // Active quests with something to do in a raid that isn't tied to a map.
    public List<RaidPlanQuest> AnyMapQuests { get; } = new();
    public List<RaidPlanNeed> Keys { get; } = new();
    public List<RaidPlanNeed> ItemsToBring { get; } = new();
}

// "I'm about to play this map - what can I get done, and what do I need?"
public static class RaidPlanner
{
    // The rest (handing items in, reaching a trader level...) happens
    // outside a raid.
    private static readonly HashSet<string> InRaidTypes = new()
    {
        "visit", "shoot", "findItem", "findQuestItem", "plantItem", "plantQuestItem", "mark", "extract", "experience", "useItem",
    };

    public static RaidPlan Build(IEnumerable<QuestTask> tasks, string mapNormalizedName)
    {
        var plan = new RaidPlan();
        var ids = new Dictionary<string, string?>();
        var keys = new Dictionary<string, List<string>>();
        var items = new Dictionary<string, (int Count, List<string> Quests)>();

        foreach (var task in tasks.Where(t => t.IsActive && !t.IsComplete).OrderBy(t => t.Name))
        {
            var here = new List<TaskObjective>();
            var anywhere = new List<TaskObjective>();
            foreach (var objective in StepsLeft(task))
            {
                var maps = MapsFor(task, objective);
                if (maps.Count == 0)
                {
                    anywhere.Add(objective);
                }
                else if (maps.Contains(mapNormalizedName))
                {
                    here.Add(objective);
                }
            }

            if (here.Count > 0)
            {
                plan.Quests.Add(new RaidPlanQuest(task, here));
            }
            if (anywhere.Any(o => !o.Optional))
            {
                plan.AnyMapQuests.Add(new RaidPlanQuest(task, anywhere));
            }

            foreach (var choice in here.SelectMany(o => o.RequiredKeys).Where(k => k.Count > 0).DistinctBy(ChoiceName))
            {
                var key = ChoiceName(choice);
                ids[key] = choice[0].Id;
                if (!keys.TryGetValue(key, out var quests))
                {
                    keys[key] = quests = new List<string>();
                }
                quests.Add(task.Name);
            }

            foreach (var objective in here)
            {
                var needed = ItemsFor(objective);
                if (needed.Count == 0)
                {
                    continue;
                }

                var name = ChoiceName(needed);
                ids[name] = needed[0].Id;
                var (count, quests) = items.GetValueOrDefault(name, (0, new List<string>()));
                quests.Add(task.Name);
                items[name] = (count + (objective.Count ?? 1), quests);
            }
        }

        plan.Keys.AddRange(keys.Select(k => new RaidPlanNeed(k.Key, k.Value) { ItemId = ids[k.Key] }));
        plan.ItemsToBring.AddRange(items.Select(i => new RaidPlanNeed($"{i.Value.Count}x {i.Key}", i.Value.Quests.Distinct().ToList()) { ItemId = ids[i.Key] }));
        return plan;
    }

    // Unfinished steps that could be done in a raid on this map.
    public static List<TaskObjective> StepsLeftOn(QuestTask task, string? mapNormalizedName) =>
        StepsLeft(task)
            .Where(o => mapNormalizedName is null || MapsFor(task, o) is var maps && (maps.Count == 0 || maps.Contains(mapNormalizedName)))
            .ToList();

    // What has to be brought along to do this step: any one of these.
    private static List<Item> ItemsFor(TaskObjective objective) =>
        objective.MarkerItem is { } marker ? new List<Item> { marker }
            : objective.Type is "plantItem" or "useItem" ? objective.Items
            : new List<Item>();

    private static IEnumerable<TaskObjective> StepsLeft(QuestTask task) =>
        task.Objectives.Where(o => !o.IsComplete && InRaidTypes.Contains(o.Type));

    // The active quests that want this boss, or one of its guards, killed on this map.
    public static List<string> QuestsAbout(BossSpawn boss, IEnumerable<QuestTask> tasks, string mapNormalizedName) =>
        tasks.Where(t => t.IsActive && !t.IsComplete &&
                StepsLeftOn(t, mapNormalizedName).Exists(o => !o.Optional && o.Type == "shoot" && o.TargetIds.Intersect(boss.MobIds).Any()))
            .Select(t => t.Name)
            .Distinct()
            .ToList();

    // How many active quests have something left to do on each map.
    public static Dictionary<string, int> CountQuestsByMap(IEnumerable<QuestTask> tasks) =>
        tasks.Where(t => t.IsActive && !t.IsComplete)
            .SelectMany(t => StepsLeft(t).SelectMany(o => MapsFor(t, o)).Distinct())
            .GroupBy(m => m)
            .ToDictionary(g => g.Key, g => g.Count());

    // tarkov.dev's descriptions leave the number out ("Eliminate Scavs").
    public static string DescribeObjective(TaskObjective objective) =>
        objective.Description +
        (objective.Count > 1 ? $" (x{objective.Count})" : string.Empty) +
        (objective.Optional ? " (optional)" : string.Empty);

    public static string ChoiceName(IReadOnlyCollection<Item> items) =>
        string.Join(" or ", items.Take(4).Select(i => i.Name)) + (items.Count > 4 ? $" (+{items.Count - 4} more)" : string.Empty);

    private static HashSet<string> MapsFor(QuestTask task, TaskObjective objective)
    {
        var maps = objective.Maps.Select(m => m.NormalizedName)
            .Concat(objective.Zones.Select(z => z.MapNormalizedName).OfType<string>())
            .ToHashSet();

        if (maps.Count == 0 && task.Map is { } taskMap)
        {
            maps.Add(taskMap.NormalizedName);
        }

        return maps;
    }
}
