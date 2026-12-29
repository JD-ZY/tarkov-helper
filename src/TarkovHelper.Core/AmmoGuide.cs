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
    // How much a player's chest can take.
    private const int ChestHealth = 85;

    // Rounds (or pellets) to the chest it takes to kill a player without
    // armour, or whose armour it goes straight through.
    public static int ChestHits(int damage) => damage <= 0 ? 0 : (ChestHealth + damage - 1) / damage;

    // Community rule of thumb, not an official formula: a round reliably
    // goes through undamaged armor once its penetration is about 10x the
    // armor's class, and sometimes gets through from about 5 below that.
    public static ArmorResult Rate(int penetration, int armorClass) =>
        penetration >= armorClass * 10 ? ArmorResult.GoesThrough
            : penetration >= armorClass * 10 - 5 ? ArmorResult.Sometimes
            : ArmorResult.Stopped;

    // Class 1 is hardly armour, and 6 is as good as it gets.
    public static string Describe(int penetration)
    {
        var classes = Enumerable.Range(2, 5).ToList();
        var through = classes.FindLast(c => Rate(penetration, c) == ArmorResult.GoesThrough);
        var sometimes = classes.Find(c => Rate(penetration, c) == ArmorResult.Sometimes);
        return (through, sometimes) switch
        {
            (0, 0) => "Armour stops it: aim for the legs",
            (0, _) => $"Sometimes goes through class {sometimes} armour",
            (6, _) => "Goes through every class of armour",
            (_, 0) => $"Goes through armour up to class {through}",
            _ => $"Goes through armour up to class {through}, and sometimes class {sometimes}",
        };
    }

    // The round that gets through the most, of those a player can buy.
    public static Ammo? BestToBuy(IEnumerable<Ammo> ammo, string caliber, PlayerCharacter character, IReadOnlySet<string> completedQuestNames) =>
        ammo.Where(a => a.Caliber == caliber && CanBuy(a, character, completedQuestNames)).MaxBy(a => a.PenetrationPower);

    // For each calibre, the round a player can buy that goes through this
    // armour and does the most damage after.
    public static List<Ammo> GoesThrough(IEnumerable<Ammo> ammo, int armorClass, PlayerCharacter character, IReadOnlySet<string> completedQuestNames) =>
        ammo.Where(a => Rate(a.PenetrationPower, armorClass) == ArmorResult.GoesThrough && CanBuy(a, character, completedQuestNames))
            .GroupBy(a => a.Caliber)
            .Select(g => g.MaxBy(a => a.Damage)!)
            .OrderByDescending(a => a.Damage)
            .ToList();

    // Traders only; the flea market has its own unlock and prices.
    public static bool CanBuy(Ammo ammo, PlayerCharacter character, IReadOnlySet<string> completedQuestNames) =>
        ammo.TraderOffers.Exists(o => IsOpen(o, character, completedQuestNames));

    public static bool IsOpen(AmmoTraderOffer offer, PlayerCharacter character, IReadOnlySet<string> completedQuestNames) =>
        offer.LoyaltyLevel <= character.LevelWith(offer.TraderName) &&
        (offer.RequiredQuestName is null || completedQuestNames.Contains(offer.RequiredQuestName));
}
