using System.Text.Json;
using TarkovHelper.Core.JsonFallback;

namespace TarkovHelper.Core.Tests;

public class SeasonTests
{
    private static Season Load() => JsonTarkovDevClient.ParseSeason(
        JsonSerializer.Deserialize<JsonElement>("""
            {"data":{"id":"s","name":"s name","start":1791204695000,"end":1814346000000,"imageLink":"https://assets.tarkov.dev/s.webp","perks":{
              "common":[{"id":"c","name":"c name","description":"c description","points":null,"exclusiveToPerks":[]}],
              "personal":[{"id":"sprinter","name":"sp name","description":"","points":-4,"exclusiveToPerks":["marathon"]},
                          {"id":"marathon","name":"ma name","description":"","points":-5,"exclusiveToPerks":[]},
                          {"id":"schizo","name":"sc name","description":"","points":2,"exclusiveToPerks":[]}]}}}
            """),
        new Dictionary<string, string>
        {
            ["s name"] = "UNTAR CONTROL", ["c name"] = "No Insurance", ["c description"] = "Insurance is unavailable",
            ["sp name"] = "Sprinter", ["ma name"] = "Marathon Runner", ["sc name"] = "Schizo",
        });

    [Fact]
    public void Season_HasItsRulesAndPerks()
    {
        var season = Load();

        Assert.Equal("UNTAR CONTROL", season.Name);
        Assert.Equal(2027, season.EndsAt.Year);
        Assert.Equal("Insurance is unavailable", Assert.Single(season.Rules).Description);
        Assert.Equal(3, season.Perks.Count);
    }

    [Fact]
    public void Points_StartAtZeroAndPerksThatHelpCostThem()
    {
        var season = Load();

        Assert.Equal(0, season.PointsLeft(new HashSet<string>()));
        Assert.Equal(-2, season.PointsLeft(new HashSet<string> { "sprinter", "schizo", "gone-from-the-data" }));
    }

    [Fact]
    public void Perks_ClashBothWays_EvenIfOnlyOneSaysSo()
    {
        var season = Load();
        var sprinter = season.Perks[0];
        var marathon = season.Perks[1];

        Assert.Equal(marathon, season.ClashOf(sprinter, new HashSet<string> { "marathon" }));
        Assert.Equal(sprinter, season.ClashOf(marathon, new HashSet<string> { "sprinter" }));
        Assert.Null(season.ClashOf(season.Perks[2], new HashSet<string> { "sprinter", "marathon" }));
    }
}
