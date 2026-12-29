using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// Where items can lie around. By tarkov.dev's own map names: night Factory
// and the dark Lab have other things than the usual ones.
public class LooseLoot
{
    private readonly Dictionary<string, List<LooseLootSpot>> _byMap;

    private readonly Lazy<ILookup<string, (string Map, int Spots)>> _mapsByItem;

    public LooseLoot(Dictionary<string, List<LooseLootSpot>>? byMap = null)
    {
        _byMap = byMap ?? new();
        _mapsByItem = new(() => _byMap.Keys.Where(m => MapNames.BaseName(m) == m)
            .SelectMany(m => ItemsOn(m).Select(i => (Item: i.Key, Map: m, Spots: i.Value)))
            .ToLookup(x => x.Item, x => (x.Map, x.Spots)));
    }

    // Every spot on a map that can have one of these items.
    public List<LooseLootSpot> SpotsFor(IReadOnlySet<string> itemIds, string map) =>
        _byMap.GetValueOrDefault(map)?.FindAll(s => s.ItemIds.Exists(itemIds.Contains)) ?? new();

    // Item ID -> how many spots it has on a map.
    public Dictionary<string, int> ItemsOn(string map) =>
        (_byMap.GetValueOrDefault(map) ?? new()).SelectMany(s => s.ItemIds).GroupBy(id => id).ToDictionary(g => g.Key, g => g.Count());

    // The maps an item can be found on, most spots first. Without the variants
    // (see MapNames), which would list some maps twice.
    public List<(string Map, int Spots)> MapsFor(string itemId) =>
        _mapsByItem.Value[itemId].OrderByDescending(m => m.Spots).ToList();
}
