using TarkovHelper.Core;
using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

public class HideoutStationRow
{
    public sealed record NeededItem(string? ItemId, string Text, bool HasEnough);

    public sealed record Requirement(string Text, bool IsMissing);

    public HideoutStationRow(
        HideoutStation station, IReadOnlyCollection<HideoutStation> stations, IEnumerable<ItemTrade> trades, PlayerCharacter character, Stash stash)
    {
        Station = station;
        MaxLevel = station.Levels.Count > 0 ? station.Levels.Max(l => l.Level) : 0;
        if (station.Levels.Find(l => l.Level == CurrentLevel + 1) is not { } next)
        {
            NextLevelStatus = "Fully built";
            return;
        }

        NextLevelStatus = $"For level {next.Level} of {MaxLevel}:";
        State = HideoutGuide.StateOf(next, stations, character, stash);
        StateText = State == HideoutState.Ready ? (next.SkillRequirements.Count > 0 ? "Ready to build, if your skills are high enough" : "Ready to build") : string.Empty;

        NextItems = next.ItemRequirements
            .Select(r => new NeededItem(
                r.Item.Id,
                $"{r.Count:N0}x {r.Item.Name}" + (r.FoundInRaid ? " (found in raid)" : string.Empty) +
                    (!KeepList.IsCurrency(r.Item.Id) && stash.CountOf(r.Item.Id) is > 0 and var have && have < r.Count ? $", have {have}" : string.Empty),
                !KeepList.IsCurrency(r.Item.Id) && HideoutGuide.HasEnough(r, stash)))
            .ToList();

        NextRequirements = next.StationRequirements
            .Select(r => new Requirement($"{r.StationName ?? r.StationId} level {r.Level}", !HideoutGuide.IsMet(r, stations)))
            .Concat(next.TraderRequirements.Select(r => new Requirement($"{r.TraderName} loyalty level {r.Level}", !HideoutGuide.IsMet(r, character))))
            .Concat(next.SkillRequirements.Select(s => new Requirement(s, false)))
            .ToList();
        if (next.BuildSeconds > 0)
        {
            NextRequirements.Add(new Requirement($"Takes {DescribeTime(next.BuildSeconds)} to build", false));
        }

        NextGives = string.Join("\n", next.Bonuses.Concat(trades.Count(t => t.IsCraft && t.Source == station.Name && t.Level == next.Level) switch
        {
            0 => Array.Empty<string>(),
            1 => new[] { "1 new thing to craft" },
            var n => new[] { $"{n} new things to craft" },
        }));
    }

    public HideoutStation Station { get; }
    public string Name => Station.Name;
    public int CurrentLevel => Station.CurrentLevel;
    public int MaxLevel { get; }
    public string NextLevelStatus { get; }
    public HideoutState? State { get; }
    public string StateText { get; } = string.Empty;
    public List<NeededItem> NextItems { get; } = new();
    public List<Requirement> NextRequirements { get; } = new();

    // What building it is good for.
    public string NextGives { get; } = string.Empty;

    private static string DescribeTime(int seconds) =>
        seconds < 3600 ? $"{seconds / 60} minutes" : seconds == 3600 ? "1 hour" : $"{seconds / 3600.0:0.#} hours";
}
