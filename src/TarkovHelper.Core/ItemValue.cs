using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// What an item is worth to this player, per inventory square, and where to
// sell it.
public static class ItemValue
{
    // Fee for listing one item on the flea market. Same formula as
    // tarkov.dev's (src/modules/flea-market-fee.mjs in the-hideout/tarkov-dev).
    public static int FleaFee(double basePrice, double price, double offerRate, double requirementRate)
    {
        if (basePrice <= 0 || price <= 0)
        {
            return 0;
        }

        var offer = Math.Log10(basePrice / price);
        var requirement = Math.Log10(price / basePrice);
        if (price < basePrice)
        {
            offer = Math.Pow(offer, 1.08);
        }
        else
        {
            requirement = Math.Pow(requirement, 1.08);
        }

        return (int)Math.Ceiling(basePrice * offerRate * Math.Pow(4, offer) + price * requirementRate * Math.Pow(4, requirement));
    }

    // Level 3 of the Intelligence Center takes 30% off the fee.
    public static int? FleaTakeHome(ItemDetails item, bool hasFeeDiscount) =>
        item.FleaPriceRub is { } price ? price - (int)(item.FleaFeeRub * (hasFeeDiscount ? 0.7 : 1)) : null;

    // Empty if nobody buys it. playerLevel is null if it hasn't been entered.
    public static string Describe(ItemDetails item, int? playerLevel, bool hasFeeDiscount)
    {
        var value = DescribeSale(item, playerLevel, hasFeeDiscount);
        return item.NormalFleaPriceRub is { } normal
            ? $"{value} No season flea price is known yet. In normal PvP it's about {normal:N0}₽.".TrimStart()
            : value;
    }

    private static string DescribeSale(ItemDetails item, int? playerLevel, bool hasFeeDiscount)
    {
        var flea = FleaTakeHome(item, hasFeeDiscount);
        var trader = item.BestTraderOffer;
        if (flea is null && trader is null)
        {
            return string.Empty;
        }

        if (trader is not null && (flea is null || trader.PriceRub >= flea))
        {
            return $"{PerSlot(item, trader.PriceRub)}. Best sold to {trader.TraderName}.";
        }

        // The season's flea market is open from level 1.
        if ((playerLevel ?? 1) >= item.MinFleaLevel)
        {
            return $"{PerSlot(item, flea!.Value)}. Best sold on the flea: about {flea:N0}₽ after the fee.";
        }

        // Nobody can sell this on the flea yet, so what a trader pays is what it's worth for now.
        if (playerLevel is not null)
        {
            return trader is null
                ? $"No trader buys it. The flea pays about {flea:N0}₽ after the fee, but you need level {item.MinFleaLevel}."
                : $"{PerSlot(item, trader.PriceRub)} from {trader.TraderName}. " +
                  $"The flea pays about {flea:N0}₽ after the fee, but you need level {item.MinFleaLevel}.";
        }

        return $"{PerSlot(item, flea!.Value)}. Best sold on the flea if you're level {item.MinFleaLevel} or higher: about {flea:N0}₽ after the fee." +
            (trader is null ? string.Empty : $" Otherwise {trader.TraderName}.");
    }

    // What a full inventory square of it sells for, before any fee.
    public static long PerSlot(ItemDetails item) =>
        (long)Math.Max(item.FleaPriceRub ?? 0, item.BestTraderOffer?.PriceRub ?? 0) * item.StackSize / item.Slots;

    // Ammo and the like share a square, so there it's a full stack that counts.
    private static string PerSlot(ItemDetails item, int price)
    {
        var perSlot = (long)price * item.StackSize / item.Slots;
        return item.StackSize > 1
            ? $"Worth {perSlot:N0}₽ per slot for a full stack of {item.StackSize}"
            : $"Worth {perSlot:N0}₽ per slot ({item.Width}x{item.Height})";
    }
}
