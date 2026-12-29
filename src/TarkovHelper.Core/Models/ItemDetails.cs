namespace TarkovHelper.Core.Models;

public class TraderOffer
{
    public required string TraderName { get; init; }
    public required int PriceRub { get; init; }
}

// Catalog-level item info (price/sell data) - distinct from the lightweight
// Item used inside quest objectives/hideout requirements, since price is a
// property of the item itself, not of any one place it's referenced.
public class ItemDetails
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string ShortName { get; init; } = string.Empty;
    public string? WikiLink { get; init; }

    // tarkov.dev's own tags: "keys", "ammo", "gun", "noFlea"...
    public List<string> Types { get; init; } = new();

    // Rolling 24h flea market average, in RUB - null if the item is
    // currently untradeable/flea-restricted rather than genuinely worth 0,
    // so callers must not treat null as "worth nothing."
    public int? FleaPriceRub { get; init; }

    // The same price in euros, if that's what this mode's flea market takes.
    public int? FleaPriceEuros { get; init; }

    // PvP's flea price, for a PvP Season item that has none of its own yet.
    public int? NormalFleaPriceRub { get; set; }

    // The single highest-paying trader offer, already converted to RUB
    // (sellToTrader entries can be priced in RUB or USD/EUR - tarkov.dev's
    // priceRUB field is the pre-converted value, avoiding a currency
    // conversion step here) - null if no trader buys this item at all.
    public TraderOffer? BestTraderOffer { get; init; }

    // Every trader that sells it for money.
    public List<AmmoTraderOffer> BuyOffers { get; init; } = new();

    // For what the player wears, shoots with or uses.
    public Gear? Gear { get; init; }

    // How the flea price has moved over the last two days, in percent.
    public double? PriceChangePercent { get; init; }

    // What it does, ready to show (see ItemStats).
    public List<string> Stats { get; init; } = new();

    // What a weapon fires, by tarkov.dev's name for it.
    public string? Caliber { get; init; }
    public double WeightKg { get; init; }

    public int Width { get; init; } = 1;
    public int Height { get; init; } = 1;
    public int Slots => Math.Max(1, Width * Height);
    public int StackSize { get; init; } = 1;

    // What listing it at FleaPriceRub costs, and the level needed to do so -
    // valuable items have a higher one than the flea market itself.
    public int FleaFeeRub { get; init; }
    public int MinFleaLevel { get; init; }
}
