using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

public record BriefingLine(string Name, string Text);

// The raid plan cut down to what can be read while a map loads.
public record RaidBriefing(string Title, string ToBring, List<BriefingLine> Lines)
{
    private const int MaxQuests = 5;
    private const int MaxNeeds = 10;
    private const int MaxBosses = 4;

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
