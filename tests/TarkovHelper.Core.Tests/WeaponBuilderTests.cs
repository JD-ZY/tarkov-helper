using System.Text.Json;
using TarkovHelper.Core.JsonFallback;
using Xunit;

namespace TarkovHelper.Core.Tests;

public class WeaponBuilderTests
{
    private const string Scope = "55818ae44bdc2dde698b456c";

    private static WeaponPart Part(string id, double recoil, double ergonomics, params PartSlot[] slots) =>
        new() { Id = id, Recoil = recoil, Ergonomics = ergonomics, Slots = slots.ToList() };

    private static PartSlot Slot(string name, bool isRequired, params string[] allowed) =>
        new() { Name = name, IsRequired = isRequired, Allowed = allowed.ToList() };

    // A rifle with a barrel, a stock, a magazine and a place for a scope.
    private static Dictionary<string, WeaponPart> Parts()
    {
        var rifle = Part("rifle", 0, 40,
            Slot("mod_barrel", true, "short", "long"), Slot("mod_stock", false, "light", "heavy"),
            Slot("mod_magazine", false, "mag30", "mag60"), Slot("mod_scope", false, "scope"));
        rifle.WeightKg = 2;
        rifle.SightRange = 100;
        rifle.Weapon = new BareWeapon { RecoilUp = 100, RecoilSideways = 200, Width = 3, Height = 1, DefaultParts = { "short", "light", "mag30" } };

        var parts = new List<WeaponPart>
        {
            rifle,
            Part("short", 0, 5, Slot("mod_muzzle", false, "brake", "can")),
            Part("long", -10, -5, Slot("mod_muzzle", false, "brake", "can")),
            Part("brake", -8, -2),
            Part("can", -5, -10),
            Part("light", -10, 10),
            Part("heavy", -25, -5),
            Part("mag30", 0, -1),
            Part("mag60", 0, -10),
            Part("scope", -50, -5),
        };
        var byId = parts.ToDictionary(p => p.Id);
        byId["can"].Category = WeaponBuilder.SilencerCategory;
        byId["scope"].Category = Scope;
        byId["scope"].SightRange = 800;
        byId["mag30"].Magazine = 30;
        byId["mag60"].Magazine = 60;
        byId["heavy"].WeightKg = 1;
        byId["long"].Growth.Left = 2;
        byId["short"].Growth.Left = 1;
        return byId;
    }

    private static string[] Ids(WeaponBuild? build) => build!.Parts.Select(p => p.Part.Id).ToArray();

    [Fact]
    public void LowestRecoil_TakesTheBestPartEverywhere_ButKeepsTheMagazineAndLeavesOutSights()
    {
        var build = new WeaponBuilder(Parts()).Build("rifle", BuildGoal.LowestRecoil, false, _ => 0);

        Assert.Equal(new[] { "long", "brake", "heavy", "mag30" }, Ids(build));
        Assert.Equal(-43, build!.RecoilChange);
        Assert.Equal(57, build.RecoilUp, 3);
        Assert.Equal(114, build.RecoilSideways, 3);
        Assert.Equal(27, build.Ergonomics);
        Assert.Equal(1, build.Parts[1].Depth);
    }

    [Fact]
    public void BestErgonomics_LeavesASlotEmptyWhenEverythingInItMakesItWorse() =>
        Assert.Equal(new[] { "short", "light", "mag30" }, Ids(new WeaponBuilder(Parts()).Build("rifle", BuildGoal.BestErgonomics, false, _ => 0)));

    [Fact]
    public void Suppressor_IsUsedEvenThoughABrakeIsBetter() =>
        Assert.Contains("can", Ids(new WeaponBuilder(Parts()).Build("rifle", BuildGoal.LowestRecoil, true, _ => 0)));

    [Fact]
    public void PartsThePlayerCantGet_AreLeftOut()
    {
        var builder = new WeaponBuilder(Parts());

        Assert.Equal(new[] { "short", "brake", "light", "mag30" }, Ids(builder.Build("rifle", BuildGoal.LowestRecoil, false, id => id is "long" or "heavy" ? null : 0)));
        Assert.Null(builder.Build("rifle", BuildGoal.LowestRecoil, false, id => id is "long" or "short" ? null : 0));
        Assert.Null(builder.Build("rifle", BuildGoal.LowestRecoil, true, id => id == "can" ? null : 0));
    }

    [Fact]
    public void PartsThatDontGoTogether_TheBetterPairWins_WhicheverOfThemSaysSo()
    {
        var parts = Parts();
        parts["brake"].Conflicts.Add("heavy");

        Assert.Equal(new[] { "long", "can", "heavy", "mag30" }, Ids(new WeaponBuilder(parts).Build("rifle", BuildGoal.LowestRecoil, false, _ => 0)));
    }

    [Fact]
    public void PartsThatFitOnEachOther_DontGoOnForever()
    {
        var parts = Parts();
        parts["brake"].Slots.Add(Slot("mod_muzzle", false, "can"));
        parts["can"].Slots.Add(Slot("mod_muzzle", false, "brake"));

        Assert.NotNull(new WeaponBuilder(parts).Build("rifle", BuildGoal.LowestRecoil, false, _ => 0));
    }

    [Fact]
    public void Quest_GetsWhatItAsksFor_AndNothingThatOnlyCostsMoney()
    {
        var limits = new BuildLimits { MinMagazine = 60, MinSightRange = 600, Categories = { WeaponBuilder.SilencerCategory } };
        var build = new WeaponBuilder(Parts()).BuildFor("rifle", limits, id => id == "short" ? 0 : 5000);

        Assert.Equal(new[] { "short", "can", "light", "mag60", "scope" }, Ids(build));
        Assert.Empty(WeaponBuilder.Misses(build!, limits));
    }

    [Fact]
    public void Quest_KeepsWhatIsOnTheWeapon_UnlessItIsInTheWay()
    {
        var parts = Parts();
        parts["light"].Growth.Right = 1;

        Assert.Contains("light", Ids(new WeaponBuilder(parts).BuildFor("rifle", new BuildLimits(), _ => 0)));
        Assert.DoesNotContain("light", Ids(new WeaponBuilder(parts).BuildFor("rifle", new BuildLimits { MaxWidth = 4 }, _ => 0)));
    }

    [Fact]
    public void Quest_PaysForLowerRecoilOnlyWhenItHasTo()
    {
        var builder = new WeaponBuilder(Parts());
        double? Price(string id) => id switch { "short" or "mag30" => 0, "heavy" => 40_000, "brake" => 50_000, _ => 5000 };

        Assert.DoesNotContain("heavy", Ids(builder.BuildFor("rifle", new BuildLimits { MaxRecoil = 300 }, Price)));
        var strict = builder.BuildFor("rifle", new BuildLimits { MaxRecoil = 195 }, Price)!;
        Assert.True(strict.RecoilUp + strict.RecoilSideways <= 195);
    }

    [Fact]
    public void Quest_ThatCantBeDone_GivesTheClosest_AndSaysWhatIsWrong()
    {
        var limits = new BuildLimits { MaxRecoil = 10, Parts = { "scope" } };
        var build = new WeaponBuilder(Parts()).BuildFor("rifle", limits, id => id == "scope" ? null : 0)!;

        Assert.Contains("scope", Ids(build));
        Assert.Equal(new[] { "Recoil" }, WeaponBuilder.Misses(build, limits));
    }

    [Fact]
    public void Size_CountsTheBiggestOnEachSide_AndTheOnesThatAlwaysAddUp()
    {
        var parts = Parts();
        parts["brake"].Growth.Left = 1;
        parts["heavy"].Growth.Right = 1;
        var build = new WeaponBuilder(parts).Build("rifle", BuildGoal.LowestRecoil, false, _ => 0)!;
        Assert.Equal(6, build.Width);

        parts["brake"].IsAlwaysBigger = true;
        Assert.Equal(7, build.Width);
        Assert.Equal(1, build.Height);
    }

    [Fact]
    public void ParseWeaponParts_TakesWeaponsAndWhatFitsOnThem()
    {
        var parts = JsonTarkovDevClient.ParseWeaponParts(JsonSerializer.Deserialize<JsonElement>("""
            {"data":{"items":{
              "gun":{"id":"gun","weight":2.5,"width":2,"height":1,"categories":["rifle"],"properties":{"propertiesType":"ItemPropertiesWeapon","ergonomics":45,
                "recoilVertical":100,"recoilHorizontal":300,"sightingRange":100,"defaultPreset":"preset","slots":[{"nameId":"mod_stock","required":true,"filters":{"allowedItems":["stock"]}}]}},
              "stock":{"id":"stock","weight":0.3,"categories":["stocks","mods"],"recoilModifier":-20.5,"ergonomicsModifier":7,"conflictingItems":["gun2"],
                "properties":{"propertiesType":"ItemPropertiesWeaponMod","increaseSize":{"right":1},"increaseSizeForced":true}},
              "preset":{"id":"preset","containsItems":[{"item":"gun","count":1},{"item":"stock","count":1}],"properties":{"propertiesType":"ItemPropertiesPreset"}},
              "apple":{"id":"apple"}}}}
            """)).ToDictionary(p => p.Id);

        Assert.Equal(new[] { "gun", "stock" }, parts.Keys.Order());
        Assert.Equal(new[] { "stock" }, parts["gun"].Weapon!.DefaultParts);
        Assert.Equal(45, parts["gun"].Ergonomics);
        Assert.True(parts["gun"].Slots[0].IsRequired);
        Assert.Equal(-20.5, parts["stock"].Recoil);
        Assert.Equal("stocks", parts["stock"].Category);
        Assert.Equal(1, parts["stock"].Growth.Right);
        Assert.True(parts["stock"].IsAlwaysBigger);
    }
}
