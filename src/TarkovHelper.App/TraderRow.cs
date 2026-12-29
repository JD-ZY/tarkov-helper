using System.Globalization;
using TarkovHelper.Core;
using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

// One trader on the traders page.
public sealed class TraderRow
{
    private const int MaxRounds = 5;

    public TraderRow(
        TraderInfo trader, PlayerCharacter character, IReadOnlyCollection<QuestTask> tasks,
        IEnumerable<Ammo> ammo, IEnumerable<ItemTrade> trades)
    {
        Trader = trader;
        MaxLevel = trader.Levels[^1].Level;
        Level = Math.Clamp(character.LevelWith(trader.Name), 1, MaxLevel);

        QuestsTotal = tasks.Count;
        QuestsDone = tasks.Count(t => t.IsComplete);
        var active = tasks.Count(t => t.IsActive && !t.IsComplete);
        Quests = $"{QuestsDone} of {QuestsTotal} quests finished" + (active > 0 ? $", {active} active" : string.Empty);

        if (trader.Levels.Find(l => l.Level == Level + 1) is not { } next)
        {
            NextLevel = "Highest level";
            return;
        }

        NextLevel = $"For level {next.Level}: " + string.Join(", ", new[]
        {
            next.PlayerLevel > 1 ? $"player level {next.PlayerLevel}" : null,
            next.Standing > 0 ? $"{next.Standing.ToString("0.##", CultureInfo.InvariantCulture)} standing" : null,
            next.Spent > 0 ? $"{next.Spent:N0} spent" : null,
        }.OfType<string>());
        IsLevelTooLow = character.Level < next.PlayerLevel;

        // What moving up is good for.
        var rounds = ammo
            .Where(a => a.TraderOffers.Exists(o => o.TraderName == trader.Name && o.LoyaltyLevel == next.Level) &&
                !a.TraderOffers.Exists(o => o.TraderName == trader.Name && o.LoyaltyLevel < next.Level))
            .OrderByDescending(a => a.PenetrationPower)
            .Select(a => a.ShortName)
            .Distinct()
            .ToList();
        var barters = trades.Count(t => !t.IsCraft && t.Source == trader.Name && t.Level == next.Level);
        Gives = string.Join("\n", new[]
        {
            rounds.Count == 0 ? null
                : $"New ammo: {string.Join(", ", rounds.Take(MaxRounds))}" + (rounds.Count > MaxRounds ? $" and {rounds.Count - MaxRounds} more" : string.Empty),
            barters switch { 0 => null, 1 => "1 new barter", _ => $"{barters} new barters" },
        }.OfType<string>());
    }

    public TraderInfo Trader { get; }
    public string Name => Trader.Name;
    public string? Picture => Trader.PictureLink;
    public int Level { get; }
    public int MaxLevel { get; }
    public string NextLevel { get; }
    public bool IsLevelTooLow { get; }
    public string Gives { get; } = string.Empty;
    public string Quests { get; }
    public int QuestsDone { get; }
    public int QuestsTotal { get; }
}
