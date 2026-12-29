using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

public enum ArmorResult
{
    Stopped,
    Sometimes,
    GoesThrough,
}

// Plain-language reading of ammo stats for players who don't know the numbers.
public static class AmmoGuide
{
    // Community rule of thumb, not an official formula: a round reliably
    // goes through undamaged armor once its penetration is about 10x the
    // armor's class, and sometimes gets through from about 5 below that.
    public static ArmorResult Rate(Ammo ammo, int armorClass) =>
        ammo.PenetrationPower >= armorClass * 10 ? ArmorResult.GoesThrough
            : ammo.PenetrationPower >= armorClass * 10 - 5 ? ArmorResult.Sometimes
            : ArmorResult.Stopped;

    // Traders only; the flea market has its own unlock and prices.
    public static bool CanBuy(Ammo ammo, int traderLevel, IReadOnlySet<string> completedQuestNames) =>
        ammo.TraderOffers.Any(o => o.LoyaltyLevel <= traderLevel &&
            (o.RequiredQuestName is null || completedQuestNames.Contains(o.RequiredQuestName)));
}
