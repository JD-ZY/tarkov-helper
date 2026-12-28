using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// Plain-language reading of ammo stats for players who don't know the numbers.
public static class AmmoGuide
{
    private const int HighestArmorClass = 6;

    // Community rule of thumb, not an official formula: a round reliably
    // goes through undamaged armor once its penetration is about 10x the
    // armor's class, and sometimes gets through from about 5 below that.
    public static string Describe(Ammo ammo)
    {
        var reliableClass = Math.Min(ammo.PenetrationPower / 10, HighestArmorClass);
        var mayBeatNextClass = reliableClass < HighestArmorClass && ammo.PenetrationPower % 10 >= 5;

        // No real armor is below class 2.
        if (reliableClass < 2)
        {
            return reliableClass == 1 && mayBeatNextClass
                ? "Aim for legs; sometimes beats class 2 armour"
                : "Aim for legs or unarmoured targets";
        }

        return reliableClass == HighestArmorClass
            ? "Good against all armour"
            : $"Good against class {reliableClass} armour" + (mayBeatNextClass ? $", sometimes class {reliableClass + 1}" : string.Empty);
    }

    // Traders only; the flea market has its own unlock and prices.
    public static bool CanBuy(Ammo ammo, int traderLevel, IReadOnlySet<string> completedQuestNames) =>
        ammo.TraderOffers.Any(o => o.LoyaltyLevel <= traderLevel &&
            (o.RequiredQuestName is null || completedQuestNames.Contains(o.RequiredQuestName)));
}
