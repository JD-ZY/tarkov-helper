using TarkovHelper.Core;
using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

public class AmmoRow
{
    public AmmoRow(Ammo ammo) => AmmoData = ammo;

    public Ammo AmmoData { get; }

    public string Name => AmmoData.ShortName;
    public string Caliber => Calibers.NameOf(AmmoData.Caliber);
    public int Damage => AmmoData.Damage * AmmoData.Pellets;
    public string DamageText => AmmoData.Pellets > 1 ? $"{AmmoData.Pellets} x {AmmoData.Damage}" : $"{AmmoData.Damage}";
    public int ChestHits => AmmoGuide.ChestHits(AmmoData.Damage);
    public string ChestHitsText => AmmoData.Pellets > 1 ? $"{ChestHits} of {AmmoData.Pellets}" : $"{ChestHits}";
    public int ArmorDamage => AmmoData.ArmorDamage;
    public int PenetrationPower => AmmoData.PenetrationPower;
    public double InitialSpeed => AmmoData.InitialSpeed;
    public string NameText => AmmoData.Tracer ? $"{Name} (tracer)" : Name;

    // The page explains the symbols.
    public string Class2 => Symbol(2);
    public string Class3 => Symbol(3);
    public string Class4 => Symbol(4);
    public string Class5 => Symbol(5);
    public string Class6 => Symbol(6);

    private string Symbol(int armorClass) => AmmoGuide.Rate(AmmoData.PenetrationPower, armorClass) switch
    {
        ArmorResult.GoesThrough => "●",
        ArmorResult.Sometimes => "◐",
        _ => "○",
    };

    // Cheapest first.
    public string TraderOffers => AmmoData.TraderOffers.Count == 0
        ? "Not sold by traders"
        : string.Join("\n", AmmoData.TraderOffers
            .OrderBy(o => o.PriceRub)
            .Select(o => $"{o.TraderName} level {o.LoyaltyLevel}, {o.PriceRub:N0}₽" +
                (o.RequiredQuestName is not null ? $", after {o.RequiredQuestName}" : string.Empty)));
}
