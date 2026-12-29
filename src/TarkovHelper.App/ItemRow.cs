using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

public class ItemRow
{
    // keep is empty if nothing needs it.
    public ItemRow(ItemDetails item, string? keep)
    {
        Item = item;
        Keep = keep ?? string.Empty;
    }

    public ItemDetails Item { get; }
    public string Id => Item.Id;
    public string Name => Item.Name;
    public string Price => (Item.FleaPriceRub ?? Item.BestTraderOffer?.PriceRub) is { } price ? $"{price:N0}₽" : string.Empty;
    public string Keep { get; }
}
