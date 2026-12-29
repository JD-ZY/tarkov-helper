using TarkovHelper.Core;
using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

public class AmmoRow
{
    public AmmoRow(Ammo ammo) => AmmoData = ammo;

    public Ammo AmmoData { get; }

    public string Name => AmmoData.ShortName;
    public string Caliber => FormatCaliber(AmmoData.Caliber);
    public int Damage => AmmoData.Damage;
    public int ArmorDamage => AmmoData.ArmorDamage;
    public int PenetrationPower => AmmoData.PenetrationPower;
    public double InitialSpeed => AmmoData.InitialSpeed;
    public string Tracer => AmmoData.Tracer ? "Yes" : "";

    // The page explains the symbols.
    public string Class2 => Symbol(2);
    public string Class3 => Symbol(3);
    public string Class4 => Symbol(4);
    public string Class5 => Symbol(5);
    public string Class6 => Symbol(6);

    private string Symbol(int armorClass) => AmmoGuide.Rate(AmmoData, armorClass) switch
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

    // tarkov.dev has the game's internal names ("Caliber1143x23ACP"), and no
    // rule turns all of them into the names people know. One that isn't here
    // is shown without the "Caliber".
    private static readonly Dictionary<string, string> CaliberNames = new()
    {
        ["Caliber12g"] = "12 gauge",
        ["Caliber20g"] = "20 gauge",
        ["Caliber23x75"] = "23x75 mm",
        ["Caliber26x75"] = "26x75 mm flares",
        ["Caliber40x46"] = "40x46 mm grenades",
        ["Caliber40mmRU"] = "40 mm VOG grenades",
        ["Caliber1143x23ACP"] = ".45 ACP",
        ["Caliber127x33"] = ".50 AE",
        ["Caliber127x55"] = "12.7x55 mm",
        ["Caliber127x99"] = ".50 BMG",
        ["Caliber366TKM"] = ".366 TKM",
        ["Caliber46x30"] = "4.6x30 mm",
        ["Caliber545x39"] = "5.45x39 mm",
        ["Caliber556x45NATO"] = "5.56x45 mm",
        ["Caliber57x28"] = "5.7x28 mm",
        ["Caliber58x42"] = "5.8x42 mm",
        ["Caliber68x51"] = "6.8x51 mm",
        ["Caliber762x25TT"] = "7.62x25 mm TT",
        ["Caliber762x35"] = ".300 Blackout",
        ["Caliber762x39"] = "7.62x39 mm",
        ["Caliber762x51"] = "7.62x51 mm",
        ["Caliber762x54R"] = "7.62x54R mm",
        ["Caliber86x70"] = ".338 Lapua Magnum",
        ["Caliber93x64"] = "9.3x64 mm",
        ["Caliber9x18PM"] = "9x18 mm PM",
        ["Caliber9x19PARA"] = "9x19 mm",
        ["Caliber9x21"] = "9x21 mm",
        ["Caliber9x33R"] = ".357 Magnum",
        ["Caliber9x39"] = "9x39 mm",
    };

    private static string FormatCaliber(string raw) =>
        CaliberNames.GetValueOrDefault(raw) ?? (raw.StartsWith("Caliber", StringComparison.Ordinal) ? raw["Caliber".Length..] : raw);
}
