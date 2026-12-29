using System.Text.Json;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.Tests;

public class LooseLootTests
{
    private const string Maps = """
        { "data": { "maps": {
            "1": { "normalizedName": "customs", "lootLoose": [
                { "position": { "x": 1, "y": 2, "z": 3 }, "items": ["gpu", "bolts"] },
                { "position": { "x": 4, "y": 5, "z": 6 }, "items": ["bolts"] },
                { "position": null, "items": ["bolts"] },
                { "position": { "x": 7, "y": 8, "z": 9 }, "items": [] } ] },
            "2": { "normalizedName": "factory", "lootLoose": [ { "position": { "x": 1, "y": 0, "z": 1 }, "items": ["bolts"] } ] },
            "3": { "normalizedName": "night-factory", "lootLoose": [
                { "position": { "x": 1, "y": 0, "z": 1 }, "items": ["bolts"] },
                { "position": { "x": 2, "y": 0, "z": 2 }, "items": ["gpu"] } ] },
            "4": { "normalizedName": "end-of-the-line" } } } }
        """;

    private static LooseLoot Load() => new(JsonTarkovDevClient.ParseLooseLoot(JsonDocument.Parse(Maps).RootElement));

    [Fact]
    public void SpotsFor_ReturnsSpotsWithAnyOfTheItems()
    {
        var loot = Load();

        var spot = Assert.Single(loot.SpotsFor(new HashSet<string> { "gpu" }, "customs"));
        Assert.Equal((1, 2, 3), (spot.X, spot.Y, spot.Z));
        Assert.Equal(2, loot.SpotsFor(new HashSet<string> { "gpu", "bolts" }, "customs").Count);
        Assert.Empty(loot.SpotsFor(new HashSet<string> { "gpu" }, "factory"));
        Assert.Empty(loot.SpotsFor(new HashSet<string> { "gpu" }, "end-of-the-line"));
        Assert.Empty(loot.SpotsFor(new HashSet<string> { "gpu" }, "unknown-map"));
    }

    [Fact]
    public void ItemsOn_CountsSpots()
    {
        Assert.Equal(new Dictionary<string, int> { ["gpu"] = 1, ["bolts"] = 2 }, Load().ItemsOn("customs"));
        Assert.Empty(Load().ItemsOn("unknown-map"));
    }

    [Fact]
    public void MapsFor_ListsMostSpotsFirst_WithoutVariants() =>
        Assert.Equal(new[] { ("customs", 2), ("factory", 1) }, Load().MapsFor("bolts"));

    [Fact]
    public void PlacesFor_OnlyHasThatMap_AndJoinsSpotsCloseTogether()
    {
        var step = new TaskObjective
        {
            Zones =
            {
                new ObjectiveZone { MapNormalizedName = "customs", X = 0, Z = 0 },
                new ObjectiveZone { MapNormalizedName = "customs", X = 10, Z = 0 },
                new ObjectiveZone { MapNormalizedName = "customs", X = 500, Z = 0 },
                new ObjectiveZone { MapNormalizedName = "woods", X = 0, Z = 0 },
            },
        };

        Assert.Equal(new[] { 5f, 500f }, ObjectiveMarkerFactory.PlacesFor(step, "customs").Select(p => p.X));
        Assert.Empty(ObjectiveMarkerFactory.PlacesFor(step, "factory"));
    }
}
