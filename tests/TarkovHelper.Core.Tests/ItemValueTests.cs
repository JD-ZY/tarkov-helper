using System.Text.Json;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.Tests;

public class ItemValueTests
{
    private static ItemDetails Item(int? flea, int? trader, int level = 15, int width = 1, int height = 1, int stack = 1, int fee = 0) => new()
    {
        Id = "x",
        Name = "x",
        FleaPriceRub = flea,
        FleaFeeRub = fee,
        BestTraderOffer = trader is { } price ? new TraderOffer { TraderName = "Therapist", PriceRub = price } : null,
        MinFleaLevel = level,
        Width = width,
        Height = height,
        StackSize = stack,
    };

    private static string Plain(string text) => text.Replace(',', '.').Replace(' ', ' ');

    [Fact]
    public void Flea_IsBestWhenItPaysMoreAfterTheFee() =>
        Assert.StartsWith(Plain("Worth 45,000₽ per slot (2x1). Best sold on the flea: about 90,000₽"),
            Plain(ItemValue.Describe(Item(100_000, 80_000, width: 2, fee: 10_000), 20, false)));

    [Fact]
    public void Trader_IsBestWhenTheFeeEatsTheDifference() =>
        Assert.Contains("Best sold to Therapist", ItemValue.Describe(Item(100_000, 95_000, fee: 10_000), 20, false));

    [Fact]
    public void IntelligenceCenter_LowersTheFee() =>
        Assert.Contains("on the flea", ItemValue.Describe(Item(100_000, 92_000, fee: 10_000), 20, true));

    [Fact]
    public void FleaLockedByLevel_IsWorthWhatTheTraderPays()
    {
        var text = Plain(ItemValue.Describe(Item(100_000, 30_000, level: 40), 20, false));
        Assert.StartsWith(Plain("Worth 30,000₽ per slot (1x1) from Therapist."), text);
        Assert.Contains("you need level 40", text);
    }

    [Fact]
    public void UnknownLevel_SaysWhichLevelTheFleaNeeds() =>
        Assert.Contains("if you're level 40 or higher", ItemValue.Describe(Item(100_000, 30_000, level: 40), null, false));

    [Fact]
    public void UnknownLevel_DoesntMatterWhenTheFleaIsOpenToEveryone() =>
        Assert.DoesNotContain("level", ItemValue.Describe(Item(100_000, 30_000, level: 1), null, false));

    [Fact]
    public void Stackables_CountAFullStack() =>
        Assert.StartsWith(Plain("Worth 6,000₽ per slot for a full stack of 60."), Plain(ItemValue.Describe(Item(null, 100, stack: 60), 20, false)));

    [Fact]
    public void NobodyBuysIt_SaysNothing() => Assert.Empty(ItemValue.Describe(Item(null, null), 20, false));

    // Worked out separately, with a Python transcription of the formula in
    // tarkov.dev's flea-market-fee.mjs. Not checked against that code itself.
    [Theory]
    [InlineData(198000, 185485, 19114)]
    [InlineData(970000, 634359, 85200)]
    [InlineData(15090, 34317, 3166)]
    public void Fee_FollowsTarkovDevsFormula(double basePrice, double price, int expected) =>
        Assert.Equal(expected, ItemValue.FleaFee(basePrice, price, 0.05, 0.05));

    // Trimmed from json.tarkov.dev's real /items response.
    [Fact]
    public void ParseItemDetails_ReadsSizeStackAndFleaRules()
    {
        const string json = """
            { "data": { "fleaMarket": { "minPlayerLevel": 15, "sellOfferFeeRate": 0.05, "sellRequirementFeeRate": 0.05 },
              "items": {
                "gpu": { "id": "gpu", "width": 2, "height": 1, "stackMaxSize": 1, "basePrice": 198000, "avg24hPrice": 185485, "minLevelForFlea": 40 },
                "salewa": { "id": "salewa", "width": 1, "height": 2, "stackMaxSize": 1, "basePrice": 15090, "avg24hPrice": null, "minLevelForFlea": 0 } } } }
            """;

        var items = JsonTarkovDevClient.ParseItemDetails(
            JsonSerializer.Deserialize<JsonElement>(json), new Dictionary<string, string>(), new Dictionary<string, string>());

        Assert.Equal((2, 40, 19114), (items["gpu"].Slots, items["gpu"].MinFleaLevel, items["gpu"].FleaFeeRub));
        Assert.Equal((2, 15, 0), (items["salewa"].Slots, items["salewa"].MinFleaLevel, items["salewa"].FleaFeeRub));
    }

    [Fact]
    public void PerSlot_CountsFullStacksAndTheBetterPrice()
    {
        var ammo = new ItemDetails { Id = "a", Name = "Ammo", FleaPriceRub = 100, StackSize = 60, BestTraderOffer = new() { TraderName = "Prapor", PriceRub = 120 } };
        var armor = new ItemDetails { Id = "b", Name = "Armour", FleaPriceRub = 90000, Width = 3, Height = 3 };

        Assert.Equal(7200, ItemValue.PerSlot(ammo));
        Assert.Equal(10000, ItemValue.PerSlot(armor));
    }
}
