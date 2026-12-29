using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// Where items can lie around. By tarkov.dev's own map names: night Factory
// and the dark Lab have other things than the usual ones.
public class LooseLoot
{
    private readonly Dictionary<string, List<LooseLootSpot>> _byMap;

    public LooseLoot(Dictionary<string, List<LooseLootSpot>>? byMap = null) => _byMap = byMap ?? new();

    // Every spot on a map that can have one of these items.
    public List<LooseLootSpot> SpotsFor(IReadOnlySet<string> itemIds, string map) =>
        _byMap.GetValueOrDefault(map)?.FindAll(s => s.ItemIds.Exists(itemIds.Contains)) ?? new();

    // Item ID -> how many spots it has on a map.
    public Dictionary<string, int> ItemsOn(string map) =>
        (_byMap.GetValueOrDefault(map) ?? new()).SelectMany(s => s.ItemIds).GroupBy(id => id).ToDictionary(g => g.Key, g => g.Count());

    // The maps an item can be found on, most spots first. Without the variants
    // (see MapNames), which would list some maps twice.
    public List<(string Map, int Spots)> MapsFor(string itemId) =>
        _byMap.Where(m => MapNames.BaseName(m.Key) == m.Key)
            .Select(m => (Map: m.Key, Spots: m.Value.Count(s => s.ItemIds.Contains(itemId))))
            .Where(m => m.Spots > 0)
            .OrderByDescending(m => m.Spots)
            .ToList();
}
