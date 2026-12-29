using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// Where the player can get something on the keep list right now.
public class HowToGet
{
    private const int MostMaps = 2;

    private readonly IReadOnlyDictionary<string, ItemDetails> _items;
    private readonly ILookup<string?, ItemTrade> _trades;
    private readonly Dictionary<string, int> _stationLevels;
    private readonly LooseLoot? _loot;
    private readonly PlayerCharacter _character;
    private readonly HashSet<string> _completedQuests;

    public HowToGet(
        IReadOnlyDictionary<string, ItemDetails> items, IEnumerable<ItemTrade> trades, IEnumerable<HideoutStation> stations,
        LooseLoot? loot, PlayerCharacter character, IEnumerable<QuestTask> tasks)
    {
        _items = items;
        _trades = trades.ToLookup(t => (string?)t.Gives.ItemId);
        _stationLevels = stations.GroupBy(s => s.Name).ToDictionary(g => g.Key, g => g.Max(s => s.CurrentLevel));
        _loot = loot;
        _character = character;
        _completedQuests = tasks.Where(t => t.IsComplete).Select(t => t.Name).ToHashSet();
    }

    public List<string> Describe(KeepListEntry entry)
    {
        var lines = new List<string>();
        var ids = entry.Items.Select(i => i.Id).OfType<string>().ToList();

        var items = ids.Select(id => _items.GetValueOrDefault(id)).OfType<ItemDetails>().ToList();

        // What a trader sells never counts as found in raid. What's crafted does.
        var canBuy = entry.FoundInRaidCount < entry.Count;
        if (canBuy && items.SelectMany(OpenOffers).MinBy(o => o.PriceRub) is { } offer)
        {
            lines.Add($"Buy from {offer.TraderName} for {offer.PriceRub:N0}₽");
        }
        else if (canBuy && ids.SelectMany(id => _trades[id])
            .FirstOrDefault(t => !t.IsCraft && t.Level <= _character.LevelWith(t.Source) && IsUnlocked(t)) is { } barter)
        {
            lines.Add($"Barter with {barter.Source}");
        }
        else if (canBuy && items.Where(IsOnFlea).MinBy(i => i.FleaPriceRub ?? i.NormalFleaPriceRub) is { } flea)
        {
            lines.Add(flea.FleaPriceRub is { } price ? $"Flea market, about {price:N0}₽" : $"Flea market, {flea.NormalFleaPriceRub:N0}₽ in normal PvP");
        }
        else if (canBuy && items.SelectMany(i => i.BuyOffers).OrderBy(o => o.RequiredQuestName is not null).ThenBy(o => o.LoyaltyLevel).FirstOrDefault() is { } later)
        {
            lines.Add($"Later from {later.TraderName}, level {later.LoyaltyLevel}" + (later.RequiredQuestName is { } quest ? $" after {quest}" : string.Empty));
        }

        if (ids.SelectMany(id => _trades[id])
            .FirstOrDefault(t => t.IsCraft && t.Level <= _stationLevels.GetValueOrDefault(t.Source) && IsUnlocked(t)) is { } craft)
        {
            lines.Add($"Craft: {craft.Source}");
        }

        var maps = ids.SelectMany(id => _loot?.MapsFor(id) ?? new())
            .GroupBy(m => m.Map)
            .Select(g => (Map: g.Key, Spots: g.Sum(m => m.Spots)))
            .OrderByDescending(m => m.Spots)
            .ToList();
        if (maps.Count > 0)
        {
            lines.Add($"Find on {string.Join(" or ", maps.Take(MostMaps).Select(m => MapNames.Display(m.Map)))}");
        }
        return lines;
    }

    private IEnumerable<AmmoTraderOffer> OpenOffers(ItemDetails item) =>
        item.BuyOffers.Where(o => AmmoGuide.IsOpen(o, _character, _completedQuests));

    private bool IsOnFlea(ItemDetails item) =>
        (item.FleaPriceRub ?? item.NormalFleaPriceRub) is not null && (_character.Level is not { } level || level >= item.MinFleaLevel);

    private bool IsUnlocked(ItemTrade trade) => trade.RequiredQuestName is not { } quest || _completedQuests.Contains(quest);
}
