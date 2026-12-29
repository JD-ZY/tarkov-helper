using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.Tests;

public class HowToGetTests
{
    private static readonly Item Bolts = new() { Id = "bolts", Name = "Bolts" };

    private static HowToGet Create(int workbench = 0, int skier = 1) => new(
        new Dictionary<string, ItemDetails>
        {
            ["bolts"] = new()
            {
                Id = "bolts", Name = "Bolts",
                BuyOffers = { new AmmoTraderOffer { TraderName = "Skier", LoyaltyLevel = 2, PriceRub = 9000 } },
            },
        },
        new[]
        {
            new ItemTrade { IsCraft = true, Source = "Workbench", Level = 2, Gives = new() { ItemId = "bolts" } },
            new ItemTrade { Source = "Prapor", Level = 1, Gives = new() { ItemId = "bolts" } },
            new ItemTrade { Source = "Jaeger", Level = 1, RequiredQuestName = "Not done", Gives = new() { ItemId = "bolts" } },
        },
        new[] { new HideoutStation { Name = "Workbench", CurrentLevel = workbench } },
        new LooseLoot(new()
        {
            ["customs"] = new() { new() { ItemIds = { "bolts" } } },
            ["woods"] = new() { new() { ItemIds = { "bolts" } }, new() { ItemIds = { "bolts" } } },
        }),
        new PlayerCharacter { TraderLevels = { ["Skier"] = skier } },
        Array.Empty<QuestTask>());

    [Fact]
    public void Describe_OnlySaysWhatThePlayerCanDoNow()
    {
        var entry = new KeepListEntry { Items = new() { Bolts }, Count = 5 };

        Assert.Equal(new[] { "Barter with Prapor", "Find on Woods or Customs" }, Create().Describe(entry));
        Assert.Equal(new[] { "Buy from Skier for 9,000₽", "Craft: Workbench", "Find on Woods or Customs" }, Create(workbench: 2, skier: 2).Describe(entry));
    }

    [Fact]
    public void Describe_FoundInRaid_CantBeBought()
    {
        var entry = new KeepListEntry { Items = new() { Bolts }, Count = 5, FoundInRaidCount = 5 };

        Assert.Equal(new[] { "Craft: Workbench", "Find on Woods or Customs" }, Create(workbench: 2, skier: 2).Describe(entry));
    }

    [Theory]
    [InlineData(20, "Flea market, about 500₽")]
    [InlineData(10, "Later from Skier, level 4 after Chumming")]
    public void Describe_NothingOpenYet_SaysWhatComesNext(int level, string expected)
    {
        var items = new Dictionary<string, ItemDetails>
        {
            ["bolts"] = new()
            {
                Id = "bolts", Name = "Bolts", FleaPriceRub = 500, MinFleaLevel = 15,
                BuyOffers = { new AmmoTraderOffer { TraderName = "Skier", LoyaltyLevel = 4, PriceRub = 100, RequiredQuestName = "Chumming" } },
            },
        };
        var howToGet = new HowToGet(items, Array.Empty<ItemTrade>(), Array.Empty<HideoutStation>(), null, new PlayerCharacter { Level = level }, Array.Empty<QuestTask>());

        Assert.Equal(new[] { expected }, howToGet.Describe(new KeepListEntry { Items = new() { Bolts }, Count = 1 }));
    }
}
