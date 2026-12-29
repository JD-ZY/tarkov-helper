using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;
using TarkovHelper.Core.Position;

namespace TarkovHelper.Core;

public record BriefingLine(string Name, string Text);

// The raid plan cut down to what can be read while a map loads.
public record RaidBriefing(string Title, string ToBring, List<BriefingLine> Lines)
{
    private const int MaxQuests = 5;
    private const int MaxNeeds = 10;
    private const int MaxBosses = 4;

    private const int MaxSteps = 9;

    // For when the player asks for it in a raid: the steps left on this map,
    // nearest first if it's known where they are.
    public static RaidBriefing DuringRaid(
        IEnumerable<QuestTask> tasks, string map, PlayerPosition? position, IEnumerable<string> extracts, Func<List<Item>, bool> hasKey)
    {
        var onMap = $" on {MapNames.Display(map)}";
        var steps = tasks.Where(t => t.IsActive && !t.IsComplete)
            .OrderBy(t => t.Name)
            .SelectMany(t => RaidPlanner.StepsLeftOn(t, map).Select(o => (Quest: t.Name, Step: o, Places: ObjectiveMarkerFactory.PlacesFor(o, map))))
            .Select(s => (s.Quest, s.Step, Place: position is { } from ? s.Places.MinBy(p => p.DistanceFrom(from)) : null))
            .OrderBy(s => s.Place?.DistanceFrom(position!.Value) ?? float.MaxValue)
            .ToList();
        var lines = steps.Take(MaxSteps).Select(s => new BriefingLine(
            s.Quest,
            (s.Place is { } place ? $"{place.DescribeFrom(position!.Value)}: " : string.Empty) +
                RaidPlanner.DescribeObjective(s.Step).Replace(onMap, string.Empty) +
                string.Concat(s.Step.RequiredKeys.Where(k => k.Count > 0 && !hasKey(k)).Select(k => $", needs {RaidPlanner.ChoiceName(k)}")))).ToList();
        if (steps.Skip(MaxSteps).Select(s => s.Quest).Except(lines.Select(l => l.Name)).ToList() is { Count: > 0 } others)
        {
            lines.Add(new BriefingLine("Also", string.Join(", ", others)));
        }
        if (steps.Count == 0)
        {
            lines.Add(new BriefingLine("Quests", "nothing left to do here"));
        }
        lines.AddRange(extracts.Select(e => new BriefingLine("Extract", e)));
        return new RaidBriefing(MapNames.Display(map), position is null ? "Take a screenshot to see how far away everything is." : string.Empty, lines);
    }

    // Null if there's nothing worth saying.
    public static RaidBriefing? Build(IEnumerable<QuestTask> tasks, string mapVariantName, MapDetails? details, GoonReport? goons = null)
    {
        var map = MapNames.BaseName(mapVariantName);
        var active = tasks.Where(t => t.IsActive).ToList();
        var plan = RaidPlanner.Build(active, map);

        // Most steps end in "on Customs", which the title says already.
        var onMap = $" on {MapNames.Display(map)}";
        var lines = plan.Quests.Take(MaxQuests)
            .Select(q => new BriefingLine(q.Name,
                q.Objectives[0].Replace(onMap, string.Empty) + (q.Objectives.Count > 1 ? $" (+{q.Objectives.Count - 1} more)" : string.Empty)))
            .ToList();
        if (plan.Quests.Count > MaxQuests)
        {
            lines.Add(new BriefingLine("Also", string.Join(", ", plan.Quests.Skip(MaxQuests).Select(q => q.Name))));
        }

        var bosses = (details?.Bosses ?? new())
            .Where(b => !b.IsTriggered && b.Chance > 0)
            .GroupBy(b => b.Name)
            .Select(g => (Name: g.Key, Chance: g.Max(b => b.Chance), IsWanted: g.Any(b => RaidPlanner.QuestsAbout(b, active, map).Count > 0)))
            .OrderByDescending(b => b.IsWanted)
            .ThenByDescending(b => b.Chance)
            .Take(MaxBosses)
            .Select(b => $"{b.Name} {Math.Round(b.Chance * 100)}%" + (b.IsWanted ? " (for a quest)" : string.Empty))
            .ToList();
        if (bosses.Count > 0)
        {
            lines.Add(new BriefingLine("Bosses", string.Join(", ", bosses)));
        }

        if (goons is not null && goons.Map == map)
        {
            lines.Add(new BriefingLine("The Goons", $"reported here {GoonReportRepository.Ago(goons, DateTime.UtcNow)}"));
        }

        if (lines.Count == 0)
        {
            return null;
        }

        var needs = plan.Keys.Concat(plan.ItemsToBring).Select(n => n.Name).ToList();
        return new RaidBriefing(
            MapNames.Display(mapVariantName) + plan.Quests.Count switch { 0 => string.Empty, 1 => ": 1 quest", var n => $": {n} quests" },
            needs.Count == 0 ? string.Empty
                : $"Bring: {string.Join(", ", needs.Take(MaxNeeds))}" + (needs.Count > MaxNeeds ? $" and {needs.Count - MaxNeeds} more" : string.Empty),
            lines);
    }
}
