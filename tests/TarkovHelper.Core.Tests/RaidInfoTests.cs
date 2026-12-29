using System.Text.Json;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Logs;
using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;
using TarkovHelper.Core.Position;

namespace TarkovHelper.Core.Tests;

public class RaidInfoTests
{
    private static readonly DateTime Start = new(2026, 12, 28, 18, 0, 0);

    [Theory]
    [InlineData(0, 100, 0, "ahead")]
    [InlineData(100, 0, 0, "right")]
    [InlineData(-100, 0, 0, "left")]
    [InlineData(0, -100, 0, "behind")]
    [InlineData(100, 0, 90, "ahead")]
    [InlineData(100, 100, 0, "ahead, right")]
    [InlineData(0, 100, 170, "behind")]
    [InlineData(-1, 100, 0, "ahead")]
    [InlineData(0, -100, -180, "ahead")]
    public void Direction_IsRelativeToWhereThePlayerFaces(float x, float z, float yaw, string expected)
    {
        var player = new PlayerPosition(500, 3, -200, yaw, Start);

        var result = RelativePosition.Of(500 + x, -200 + z, player);

        Assert.Equal(expected, result.Direction);
        Assert.Equal((int)MathF.Round(MathF.Sqrt(x * x + z * z)), result.Metres);
    }

    [Theory]
    [InlineData(20, 11.5f, "↑ 20 m, ahead")]
    [InlineData(20, 13.5f, "↑ 20 m, ahead, 3 m up")]
    [InlineData(20, 7.5f, "↑ 20 m, ahead, 3 m down")]
    [InlineData(300, 60f, "↑ 300 m, ahead")]
    public void Height_IsMentionedOnlyForAnotherFloorNearby(float ahead, float y, string expected)
    {
        // Standing on a floor at 10.5.
        var player = new PlayerPosition(0, 11.95f, 0, 0, Start);

        Assert.Equal(expected, RelativePosition.Of(new MapPoint { Y = y, Z = ahead }, player).Text);
    }

    [Theory]
    [InlineData("factory4_night", "night-factory")]
    [InlineData("Sandbox_high", "ground-zero-21")]
    [InlineData("laboratory_dark", "the-lab-dark")]
    [InlineData("bigmap", "customs")]
    [InlineData("nonsense", null)]
    public void VariantName_TellsNightFactoryApart(string nameId, string? expected)
    {
        Assert.Equal(expected, MapNameResolver.ToVariantName(nameId));
        if (expected is not null)
        {
            Assert.Equal(MapNameResolver.ToNormalizedName(nameId), MapNames.BaseName(expected));
        }
    }

    private const string Prefix = "2026-12-28 18:00:00.000|1.4.0.0.49581|Info|application|";
    private const string Scene = Prefix + "scene preset path:maps/customs_preset.bundle rcid:bigmap.scenespreset.asset\n";
    private const string Countdown = Prefix + "GameStarting:51.49(24.38) real:59.99(24.95) diff:8.5\n";
    private const string Started = Prefix + "GameStarted:63.21(11.71) real:72.03(12.03) diff:8.82\n";

    [Fact]
    public void RaidStarted_IsScavOnlyWithoutACountdown()
    {
        using var watcher = new GameLogWatcher();
        var raids = new List<bool>();
        watcher.RaidStarted += (_, e) => raids.Add(e.IsScav);

        watcher.ProcessChunk(Scene + Countdown + Started, isApplicationLog: true);
        watcher.ProcessChunk(Scene + Started, isApplicationLog: true);

        // A countdown that was cancelled says nothing about the next raid.
        watcher.ProcessChunk(Scene + Countdown, isApplicationLog: true);
        watcher.ProcessChunk(Scene + Started, isApplicationLog: true);

        Assert.Equal(new[] { false, true, true }, raids);
    }

    private const string Selected = Prefix + "PrepareSelectedProfileLocally ProfileId:0123456789abcdef01234567 AccountId:1\n";

    private static string Found(string profileId) =>
        Prefix + $"TRACE-NetworkGameCreate profileStatus: 'Profileid: {profileId}, Status: Busy, RaidMode: Online, Location: bigmap, shortId: A1B2C3'\n";

    [Fact]
    public void RaidStarted_ProfileDecidesWhenKnown()
    {
        using var watcher = new GameLogWatcher();
        var raids = new List<bool>();
        watcher.RaidStarted += (_, e) => raids.Add(e.IsScav);

        // Rejoining a raid as a PMC has no countdown.
        watcher.ProcessChunk(Selected + Scene + Found("0123456789abcdef01234567") + Started, isApplicationLog: true);
        watcher.ProcessChunk(Scene + Found("0123456789abcdef01234568") + Started, isApplicationLog: true);

        // PvE: nothing about the profile, and the last raid's doesn't count.
        watcher.ProcessChunk(Scene + Countdown + Started, isApplicationLog: true);

        Assert.Equal(new[] { false, true, false }, raids);
    }

    [Theory]
    [InlineData("Network game matching cancelled.")]
    [InlineData("Network game matching aborted. ErrorCode: 0")]
    [InlineData("Session mode: Pve")]
    public void MapLoading_CanBeCalledOff(string line)
    {
        using var watcher = new GameLogWatcher();
        var cancelled = 0;
        watcher.MapLoadingCancelled += (_, _) => cancelled++;

        watcher.ProcessChunk(Prefix + line + "\n", isApplicationLog: true);
        watcher.ProcessChunk(Scene + Countdown + Started + Prefix + line + "\n", isApplicationLog: true);
        Assert.Equal(0, cancelled);

        watcher.ProcessChunk(Scene + Prefix + line + "\n", isApplicationLog: true);
        Assert.Equal(1, cancelled);
    }

    // Trimmed from json.tarkov.dev's real /maps response.
    private const string MapsJson = """
        { "data": { "maps": { "1": { "normalizedName": "reserve", "raidDuration": 40,
          "hazards": [
            { "hazardType": "minefield", "outline": [ {"x":1,"y":0,"z":2}, {"x":3,"y":0,"z":4}, {"x":5,"y":0,"z":6} ] },
            { "hazardType": "sniper", "outline": [] } ],
          "bosses": [
            { "mob": "bossGluhar", "spawnChance": 0.6, "spawnTime": -1, "spawnTrigger": null, "spawnLocations": [
              { "name": "ZoneBarrack", "spawnKey": "ZoneBarrack", "chance": 0.25, "positions": [ {"x":10,"y":0,"z":20} ] } ] },
            { "mob": "PmcBot", "spawnChance": 0.4, "spawnTime": 1470, "spawnTrigger": null, "spawnLocations": [
              { "name": "ZoneRail", "spawnKey": "ZoneRail", "chance": 1, "positions": [ {"x":1,"y":0,"z":1} ] } ] },
            { "mob": "PmcBot", "spawnChance": 0.8, "spawnTime": -1, "spawnTrigger": "Switch", "spawnLocations": [
              { "name": "ZoneSub", "spawnKey": "ZoneSub", "chance": 1, "positions": [ {"x":2,"y":0,"z":2} ] } ] },
            { "mob": "bossWedge", "spawnChance": 1, "spawnTime": 9999, "spawnTrigger": null, "spawnLocations": [] },
            { "mob": "bossPartisan", "spawnChance": 0.25, "spawnTime": 900, "spawnTrigger": null, "spawnLocations": [] },
            { "mob": "pmcBEAR", "spawnChance": 1, "spawnTime": -1, "spawnTrigger": null, "spawnLocations": [] },
            { "mob": "gifter", "spawnChance": 1, "spawnTime": -1, "spawnTrigger": null, "spawnLocations": [] },
            { "mob": "followerBully", "spawnChance": 1, "spawnTime": -1, "spawnTrigger": null, "spawnLocations": [] }
          ] } } } }
        """;

    private static MapDetails Reserve() => JsonTarkovDevClient.ParseMapDetails(
        JsonSerializer.Deserialize<JsonElement>(MapsJson),
        new Dictionary<string, string> { ["bossGluhar"] = "Glukhar", ["PmcBot"] = "Raider", ["bossWedge"] = "The\nWedge" })["reserve"];

    // tarkov.dev gives some new ones their own key as a translation.
    [Theory]
    [InlineData("tr_eol_DESC", "Transit to End of the Line")]
    [InlineData("A way out", "A way out")]
    public void Transit_WithoutAProperName_SaysWhereItGoes(string translation, string expected)
    {
        const string json = """
            { "data": { "maps": {
              "a": { "normalizedName": "woods", "transits": [ { "description": "tr_eol_DESC", "map": "b", "position": { "x": 1, "y": 2, "z": 3 } } ] },
              "b": { "normalizedName": "end-of-the-line" } } } }
            """;
        var maps = JsonTarkovDevClient.ParseMapDetails(
            JsonSerializer.Deserialize<JsonElement>(json), new Dictionary<string, string> { ["tr_eol_DESC"] = translation });

        Assert.Equal(expected, Assert.Single(maps["woods"].Transits).Name);
    }

    [Fact]
    public void ScavSpawns_AreToldApartFromSniperScavsAndPlayers()
    {
        const string json = """
            { "data": { "maps": { "a": { "normalizedName": "the-lab", "accessKeys": ["keycard"], "spawns": [
                { "position": { "x": 1 }, "sides": ["scav"], "categories": ["player", "bot"], "zoneName": "ZoneDormitory" },
                { "position": { "x": 2 }, "sides": ["scav"], "categories": ["bot"], "zoneName": "ZoneSnipeTower" },
                { "position": { "x": 3 }, "sides": ["scav"], "categories": ["bot", "sniper"] },
                { "position": { "x": 4 }, "sides": ["scav"], "categories": ["player", "botpmc"] },
                { "position": { "x": 5 }, "sides": ["pmc"], "categories": ["player"] },
                { "position": { "x": 6 }, "sides": ["scav"], "categories": ["boss"] } ] } } } }
            """;
        var map = JsonTarkovDevClient.ParseMapDetails(JsonSerializer.Deserialize<JsonElement>(json), new Dictionary<string, string>())["the-lab"];

        Assert.Equal(1, Assert.Single(map.ScavSpawns).X);
        Assert.Equal(new[] { 2f, 3f }, map.SniperScavs.Select(s => s.X));
        Assert.Equal("keycard", Assert.Single(map.AccessItems));
    }

    [Fact]
    public void MapDetails_HasHazardsWithAnOutline()
    {
        var hazard = Assert.Single(Reserve().Hazards);
        Assert.Equal("minefield", hazard.Type);
        Assert.Equal(6, hazard.Outline[2].Z);
    }

    [Fact]
    public void MapDetails_ListsOnlyBosses() =>
        Assert.Equal(new[] { "The Wedge", "Glukhar", "Raider", "bossPartisan" }, Reserve().Bosses.Select(b => b.Name));

    [Fact]
    public void BossLocation_IncludesTheChanceOfTheBossBeingThereAtAll()
    {
        var location = Assert.Single(Reserve().Bosses.Single(b => b.Name == "Glukhar").Locations);
        Assert.Equal(0.15, location.Chance, precision: 5);
        Assert.Equal(20, Assert.Single(location.Positions).Z);
    }

    [Fact]
    public void TriggeredSpawns_DontRaiseTheChanceOfOnesThatComeByThemselves()
    {
        var raiders = Reserve().Bosses.Single(b => b.Name == "Raider");
        Assert.Equal(0.4, raiders.Chance);
        Assert.False(raiders.IsTriggered);
        Assert.Equal(24, raiders.FromMinutes);
        Assert.Equal("ZoneRail", Assert.Single(raiders.Locations).Zone);

        Assert.True(Reserve().Bosses.Single(b => b.Name == "The Wedge").IsTriggered);
    }
}
