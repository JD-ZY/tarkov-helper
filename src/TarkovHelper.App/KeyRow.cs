using TarkovHelper.Core;
using TarkovHelper.Core.Maps;

namespace TarkovHelper.App;

public class KeyRow
{
    public sealed record MapLink(string Label, string NormalizedName);

    private readonly KeyInfo _key;

    public KeyRow(KeyInfo key, bool isOwned)
    {
        _key = key;
        IsOwned = isOwned;
    }

    public bool IsOwned { get; set; }

    public string Id => _key.Id;
    public string Name => _key.Name;
    public bool IsNeededNow => _key.IsNeededForActiveQuest;
    public string Quests => string.Join(", ", _key.Quests);
    public int PriceRub => _key.Item?.FleaPriceRub ?? _key.Item?.NormalFleaPriceRub ?? 0;

    // Marked if it's only known for normal PvP.
    public string Price => PriceRub == 0 ? string.Empty : (_key.Item?.FleaPriceRub is null ? "PvP: " : string.Empty) + $"{PriceRub:N0}₽";

    public List<MapLink> Maps => _key.Doors.OrderBy(d => d.Key)
        .Select(d => new MapLink(MapNames.Display(d.Key) + (d.Value > 1 ? $" ({d.Value} doors)" : string.Empty), d.Key))
        .ToList();

    public string FirstMap => _key.Doors.Keys.Order().FirstOrDefault() ?? "~";
}
