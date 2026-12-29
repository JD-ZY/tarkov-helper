using System.Globalization;
using TarkovHelper.Core;
using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

// One line of the gear page.
public sealed class GearRow
{
    public GearRow(ItemDetails item, ItemDetails sold, IEnumerable<ItemTrade> trades, PlayerCharacter character, IReadOnlySet<string> completedQuests)
    {
        Item = item;
        Sold = sold;
        Gear = item.Gear!;
        Caliber = Gear.Caliber is { } caliber ? Calibers.NameOf(caliber) : string.Empty;

        var barters = trades.Where(t => !t.IsCraft).ToList();
        var open = barters.Where(t => t.Level <= character.LevelWith(t.Source) && (t.RequiredQuestName is not { } quest || completedQuests.Contains(quest))).ToList();
        IsForSale = sold.BuyOffers.Exists(o => AmmoGuide.IsOpen(o, character, completedQuests)) || open.Count > 0;

        var flea = sold.FleaPriceRub ?? sold.NormalFleaPriceRub;
        LowestPrice = sold.BuyOffers.Select(o => o.PriceRub).Append(flea ?? int.MaxValue).Min();
        var sources = sold.BuyOffers
            .OrderBy(o => o.PriceRub)
            .Select(o => $"{o.TraderName} level {o.LoyaltyLevel}, {o.PriceRub:N0}₽" + (o.RequiredQuestName is { } quest ? $", after {quest}" : string.Empty))
            .Concat(barters.GroupBy(t => (t.Source, t.Level)).OrderBy(g => g.Key.Level).Select(g => $"Barter with {g.Key.Source} level {g.Key.Level}"))
            .ToList();
        if (flea is { } price)
        {
            sources.Add($"Flea market{(sold.FleaPriceRub is null ? " (normal PvP)" : string.Empty)}, {price:N0}₽");
        }
        sources.AddRange(trades.Where(t => t.IsCraft).Select(t => $"Craft: {t.Source} level {t.Level}").Distinct());
        Sources = sources.Count > 0 ? string.Join("\n", sources) : "Not sold";
    }

    public ItemDetails Item { get; }

    // What traders sell: for a weapon, the complete one.
    public ItemDetails Sold { get; }
    public Gear Gear { get; }
    public string PictureId => Sold.Id;
    public string Name => Item.Name;
    public string Caliber { get; }
    public string Fires => Gear.IsAutomatic ? $"{Gear.FireRate} rpm" : "Single";
    public int FireRate => Gear.IsAutomatic ? Gear.FireRate : 0;
    public string Recoil => $"{Gear.RecoilUp} / {Gear.RecoilSideways}";
    public string Covers => string.Join(", ", Gear.Covers);
    public string? Material => Gear.Material switch
    {
        "ArmoredSteel" => "Steel",
        "Titan" => "Titanium",
        "UHMWPE" => "Polyethylene",
        var other => other,
    };
    public string Weight => $"{Gear.WeightKg.ToString("0.##", CultureInfo.InvariantCulture)} kg";
    public string Does => string.Join("\n", Item.Stats);

    // Squares gained by putting things in it.
    public int Saves => Gear.Capacity - Item.Slots;
    public string Size => $"{Item.Width}x{Item.Height}";
    public int Slots => Item.Slots;
    public string Speed => Percent(Gear.Speed);
    public string Turning => Percent(Gear.Turning);
    public string Handling => Percent(Gear.Handling);
    public string Hearing => Percent(Gear.Hearing);
    public string Distortion => Percent(Gear.Distortion, sign: string.Empty);
    public bool IsForSale { get; }
    public int LowestPrice { get; }
    public string Sources { get; }

    private static string Percent(double value, string sign = "+") =>
        value == 0 ? "-" : (value > 0 ? sign : string.Empty) + value.ToString("0.#", CultureInfo.InvariantCulture) + "%";
}
