using System.Text.Json;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.Tests;

// Trimmed from json.tarkov.dev's real items.
public class ItemStatsTests
{
    [Theory]
    [InlineData(85, 1)]
    [InlineData(84, 2)]
    [InlineData(43, 2)]
    [InlineData(42, 3)]
    [InlineData(0, 0)]
    public void ChestHits_RoundsUp(int damage, int expected) => Assert.Equal(expected, AmmoGuide.ChestHits(damage));

    private static List<string> Describe(string properties) => ItemStats.Describe(JsonDocument.Parse(properties).RootElement);

    [Fact]
    public void Ammo_SaysWhatItGoesThrough()
    {
        Assert.Equal(
            new[] { "Damage 54, penetration 31", "Goes through armour up to class 3" },
            Describe("""{ "propertiesType": "ItemPropertiesAmmo", "damage": 54, "penetrationPower": 31, "projectileCount": 1 }"""));
        Assert.Equal(
            "Damage 8 x 39, penetration 3",
            Describe("""{ "propertiesType": "ItemPropertiesAmmo", "damage": 39, "penetrationPower": 3, "projectileCount": 8 }""")[0]);
    }

    [Theory]
    [InlineData(3, "Armour stops it: aim for the legs")]
    [InlineData(18, "Sometimes goes through class 2 armour")]
    [InlineData(28, "Goes through armour up to class 2, and sometimes class 3")]
    [InlineData(57, "Goes through armour up to class 5, and sometimes class 6")]
    [InlineData(64, "Goes through every class of armour")]
    public void Penetration_InWords(int penetration, string expected) => Assert.Equal(expected, AmmoGuide.Describe(penetration));

    [Fact]
    public void Armor_TellsPlatesFromWhatIsAroundThem()
    {
        Assert.Equal(
            new[] { "Class 6 with the plates it comes with, class 3 around them", "Rounds with penetration 60 or more usually go through", "Durability 510, -9% speed, -5.5% turning" },
            Describe("""
                { "propertiesType": "ItemPropertiesArmor", "class": 6, "durability": 510, "speedPenalty": -0.09, "turnPenalty": -0.055, "ergoPenalty": 0,
                  "armorSlots": [ { "nameId": "Front_plate" }, { "nameId": "Soft_armor_front", "class": 3 } ] }
                """));
        Assert.Equal("Armour class 2", Describe("""{ "propertiesType": "ItemPropertiesArmor", "class": 2, "armorSlots": [ { "nameId": "Soft_armor_front", "class": 2 } ] }""")[0]);

        // A rig without armour, and one with a number missing.
        Assert.Equal(new[] { "Holds 16 squares" }, Describe("""{ "propertiesType": "ItemPropertiesChestRig", "class": null, "capacity": 16 }"""));
    }

    [Fact]
    public void Stims_GroupWhatHappensAtTheSameTime() =>
        Assert.Equal(
            new[] { "Treats pain, contusion", "For 5 min: +1 health a second, +20 Stress Resistance", "After 4.5 min, for 30 s: shaking hands, tunnel vision" },
            Describe("""
                { "propertiesType": "ItemPropertiesStim", "cures": ["Pain", "Contusion"], "stimEffects": [
                    { "delay": 1, "duration": 300, "value": 1, "percent": false, "type": "HealthRate" },
                    { "delay": 1, "duration": 300, "value": 20, "percent": false, "type": "Skill", "skill": "StressResistance" },
                    { "delay": 270, "duration": 30, "value": 0, "type": "HandsTremor" }, { "delay": 270, "duration": 30, "value": 0, "type": "QuantumTunnelling" },
                    { "delay": 400, "duration": 30, "value": 0, "type": "SomethingNew" } ] }
                """));

    [Theory]
    [InlineData("""{ "propertiesType": "ItemPropertiesKey", "uses": 20 }""", "Works 20 times")]
    [InlineData("""{ "propertiesType": "ItemPropertiesKey", "uses": 1 }""", "Works once")]
    [InlineData("""{ "propertiesType": "ItemPropertiesWeaponMod", "ergonomics": 17, "recoilModifier": -0.205 }""", "+17 ergonomics, -20.5% recoil")]
    [InlineData("""{ "propertiesType": "ItemPropertiesFoodDrink", "energy": 50, "hydration": -5 }""", "+50 energy, -5 hydration")]
    public void OneLiners(string properties, string expected) => Assert.Equal(expected, Assert.Single(Describe(properties)));

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("""{ "propertiesType": "ItemPropertiesKey", "uses": 0 }""")]
    [InlineData("""{ "propertiesType": "ItemPropertiesHeadphone", "ambientVolume": -50 }""")]
    public void NothingToSay(string properties) => Assert.Empty(Describe(properties));

    [Fact]
    public void CompleteWeapon_TakesWhatItFiresFromTheBareOne()
    {
        var items = JsonTarkovDevClient.ParseItemDetails(
            JsonDocument.Parse("""
                { "data": { "items": {
                    "ak": { "id": "ak", "properties": { "propertiesType": "ItemPropertiesWeapon", "caliber": "Caliber545x39", "fireRate": 650, "ergonomics": 40, "recoilVertical": 100, "recoilHorizontal": 300 } },
                    "full": { "id": "full", "properties": { "propertiesType": "ItemPropertiesPreset", "baseItem": "ak", "ergonomics": 48, "recoilVertical": 71, "recoilHorizontal": 181 } },
                    "round": { "id": "round", "properties": { "propertiesType": "ItemPropertiesAmmo", "caliber": "Caliber545x39" } },
                    "bolts": { "id": "bolts" } } } }
                """).RootElement,
            new Dictionary<string, string>(), new Dictionary<string, string>());

        Assert.Equal(new[] { "5.45x39 mm, 650 rounds a minute", "Ergonomics 48, recoil 71 up and 181 sideways" }, items["full"].Stats);
        Assert.Equal(("Caliber545x39", "Caliber545x39", (string?)null), (items["ak"].Caliber, items["full"].Caliber, items["round"].Caliber));
        Assert.Empty(items["bolts"].Stats);
    }

    [Fact]
    public void BestToBuy_OnlyCountsWhatThePlayerCanGet()
    {
        Ammo Round(string id, int penetration, int level) => new()
        {
            Id = id, Name = id, ShortName = id, Caliber = "a", Damage = 1, ArmorDamage = 1, PenetrationPower = penetration, FragmentationChance = 0,
            RicochetChance = 0, InitialSpeed = 1, Tracer = false,
            TraderOffers = { new AmmoTraderOffer { TraderName = "Prapor", LoyaltyLevel = level, PriceRub = 1 } },
        };

        var ammo = new[] { Round("weak", 20, 1), Round("better", 30, 2), Round("best", 50, 4) };
        Assert.Equal("better", AmmoGuide.BestToBuy(ammo, "a", new PlayerCharacter { TraderLevel = 2 }, new HashSet<string>())?.Id);
        Assert.Null(AmmoGuide.BestToBuy(ammo, "b", new PlayerCharacter { TraderLevel = 4 }, new HashSet<string>()));
    }
}
