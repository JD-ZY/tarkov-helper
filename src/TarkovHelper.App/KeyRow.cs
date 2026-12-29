using TarkovHelper.Core;
using TarkovHelper.Core.Maps;

namespace TarkovHelper.App;

public class KeyRow
{
    public sealed record MapLink(string Label, string NormalizedName);

    private readonly KeyInfo _key;

    public KeyRow(KeyInfo key) => _key = key;

    public string Id => _key.Id;
    public string Name => _key.Name;
    public bool IsNeededNow => _key.IsNeededForActiveQuest;
    public string Quests => string.Join(", ", _key.Quests);
    public int PriceRub => _key.Item?.FleaPriceRub ?? 0;
    public string Price => PriceRub > 0 ? $"{PriceRub:N0}₽" : string.Empty;

    public List<MapLink> Maps => _key.Doors.OrderBy(d => d.Key)
        .Select(d => new MapLink(MapNames.Display(d.Key) + (d.Value > 1 ? $" ({d.Value} doors)" : string.Empty), d.Key))
        .ToList();

    public string FirstMap => _key.Doors.Keys.Order().FirstOrDefault() ?? "~";
}
