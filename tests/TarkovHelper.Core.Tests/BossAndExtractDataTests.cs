using System.Net;
using System.Text.Json;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.Tests;

public class BossAndExtractDataTests
{
    // Trimmed from json.tarkov.dev's real response.
    private const string Maps = """
        { "data": {
          "goonReports": [ { "map": "1", "timestamp": "1798490121000" }, { "map": "gone", "timestamp": "1798490121000" } ],
          "mobs": {
            "bossGluhar": { "imagePortraitLink": "https://assets.tarkov.dev/glukhar-portrait.png",
              "items": [ { "id": "ifak", "attributes": { "difficulty": "normal", "prevalence": 69.66 } }, { "id": "rare", "attributes": { "prevalence": 0.4 } }, { "id": "x", "attributes": null } ],
              "health": [ { "id": "Head", "max": 70 }, { "id": "Chest", "max": 220 }, { "id": "LeftArm", "max": 100 } ],
              "equipment": [
                { "item": "vest3", "attributes": { "slot": "TacticalVest" } }, { "item": "plate4", "attributes": { "slot": "Front_plate" } },
                { "item": "plate5", "attributes": { "slot": "Front_plate" } }, { "item": "hat", "attributes": { "slot": "Headwear" } } ] },
            "PmcBot": { "health": [], "equipment": null } },
          "maps": {
            "1": { "normalizedName": "night-factory", "raidDuration": 40, "bosses": [
                { "mob": "bossGluhar", "spawnChance": 0.6, "spawnTime": -1, "escorts": [
                    { "mob": "scout", "amount": [ { "count": 2, "chance": 1 } ] }, { "mob": "assault", "amount": [ { "count": 1, "chance": 0.5 }, { "count": 2, "chance": 0.5 } ] } ] },
                { "mob": "PmcBot", "spawnChance": 0.4, "spawnTime": -1, "escorts": [ { "mob": "PmcBot", "amount": [ { "count": 3, "chance": 1 } ] } ] },
                { "mob": "PmcBot", "spawnChance": 0.3, "spawnTime": -1 } ] },
            "2": { "normalizedName": "woods", "extracts": [
                { "name": "V-Ex", "faction": "pmc", "position": { "x": 1, "z": 1 }, "transferItem": { "item": "5449016a4bdc2d6f028b456f" } },
                { "name": "V-Ex_UN", "faction": "pmc", "position": { "x": 1, "z": 1 } },
                { "name": "UN Roadblock", "faction": "pmc", "position": { "x": -536, "z": 287 } } ] },
            "3": { "normalizedName": "ground-zero", "extracts": [
                { "name": "UN Roadblock", "faction": "pmc", "position": { "x": -528, "z": 288 } },
                { "name": "Emercom", "faction": "pmc", "position": { "x": 152, "z": -97 } } ] } } } }
        """;

    private static readonly Dictionary<string, string> Names = new()
    {
        ["bossGluhar"] = "Glukhar", ["scout"] = "Glukhar Guard (Scout)", ["assault"] = "Glukhar Guard (Assault)", ["PmcBot"] = "Raider",
        ["V-Ex_UN"] = "UN V-Ex",
    };

    private static JsonElement Root(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public void MapDetails_HaveMortarZonesAndPadlocks()
    {
        var maps = JsonTarkovDevClient.ParseMapDetails(Root("""
            { "data": { "maps": {
                "1": { "normalizedName": "customs",
                    "artillery": { "zones": [ { "id": "13", "outline": [ { "x": 49.5, "z": -48.5 }, { "x": 248.5, "z": -48.5 }, { "x": 248.5, "z": -195.5 } ] }, { "id": "14" } ] },
                    "padlocks": [ { "id": "a", "position": { "x": 196.15, "y": 8.68, "z": -130.81 } }, { "id": "b" } ] },
                "2": { "normalizedName": "the-lab", "artillery": {} } } } }
            """), new Dictionary<string, string>());

        Assert.Equal(3, Assert.Single(maps["customs"].MortarZones).Outline.Count);
        Assert.Equal(8.68f, Assert.Single(maps["customs"].Padlocks).Y);
        Assert.Empty(maps["the-lab"].MortarZones);
        Assert.Empty(maps["the-lab"].Padlocks);
    }

    [Fact]
    public void Bosses_HaveHealthArmorAndGuards()
    {
        var classes = JsonTarkovDevClient.ParseArmorClasses(Root("""
            { "data": { "items": {
                "vest3": { "properties": { "class": 3 } }, "plate4": { "properties": { "class": 4 } }, "plate5": { "properties": { "class": 5 } },
                "hat": { "properties": { "class": null } }, "bolts": { "properties": null }, "gun": {} } } }
            """));
        var bosses = JsonTarkovDevClient.ParseMapDetails(Root(Maps), Names, null, classes)["night-factory"].Bosses;

        var glukhar = bosses[0];
        Assert.Equal(new[] { "ifak" }, glukhar.Loot.Keys);
        Assert.Equal((390, 70, 220), (glukhar.Health, glukhar.HeadHealth, glukhar.ChestHealth));

        // Going by the plates and not the vest around them.
        Assert.Equal(new[] { 4, 5 }, glukhar.BodyArmor);
        Assert.Empty(glukhar.HeadArmor);

        // Both kinds of guard together.
        var guards = Assert.Single(glukhar.Guards);
        Assert.Equal(("Glukhar Guard", 3, 4), (guards.Name, guards.Min, guards.Max));

        // Not every group of raiders is the same size.
        var raiders = Assert.Single(bosses[1].Guards);
        Assert.Equal(("Raider", 0, 3), (raiders.Name, raiders.Min, raiders.Max));
        Assert.Equal(0, bosses[1].Health);
    }

    [Fact]
    public void Extracts_LeaveOutTheOtherModesCar_AndOnesFromAnotherMap()
    {
        var normal = JsonTarkovDevClient.ParseExtracts(Root(Maps), Names);

        Assert.Equal(new[] { "V-Ex", "UN Roadblock" }, normal["woods"].Select(e => e.Name));
        Assert.Equal(new[] { "Emercom" }, normal["ground-zero"].Select(e => e.Name));
        Assert.DoesNotContain(normal["woods"], e => e.IsHeldByUn);
        Assert.Equal(new[] { false, true }, JsonTarkovDevClient.ParseExtracts(Root(Maps), Names, null, isSeason: true)["woods"].Select(e => e.IsHeldByUn));

        // In the season it's the other one that costs money.
        var season = JsonTarkovDevClient.ParseExtracts(Root(Maps.Replace("\"V-Ex\"", "\"x\"").Replace("\"V-Ex_UN\"", "\"V-Ex\"").Replace("\"x\", \"f", "\"V-Ex_UN\", \"f")), Names, null, true);
        Assert.Equal(new[] { "UN V-Ex", "UN Roadblock" }, season["woods"].Select(e => e.Name));
    }

    [Fact]
    public void GoonReports_UseTheNewestRecentOne()
    {
        var report = Assert.Single(JsonTarkovDevClient.ParseGoonReports(Root(Maps)));
        Assert.Equal("factory", report.Map);

        var older = new GoonReport { Map = "woods", SeenAt = report.SeenAt.AddHours(-2) };
        var reports = new[] { older, report };
        Assert.Same(report, GoonReportRepository.Latest(reports, report.SeenAt.AddHours(1)));
        Assert.Null(GoonReportRepository.Latest(reports, report.SeenAt.AddHours(25)));
        Assert.EndsWith("Factory, 9 hours ago", GoonReportRepository.Describe(report, report.SeenAt.AddHours(9.5)));
        Assert.EndsWith("Factory, an hour ago", GoonReportRepository.Describe(report, report.SeenAt.AddMinutes(90)));
        Assert.EndsWith("Factory, 5 min ago", GoonReportRepository.Describe(report, report.SeenAt.AddMinutes(5)));
    }

    [Fact]
    public async Task Pictures_AreDownloadedOnce_AndOnlyFromTarkovDev()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"pictures-{Guid.NewGuid():N}");
        try
        {
            var handler = new Handler();
            var pictures = new PictureRepository(folder, new HttpClient(handler));
            var path = await pictures.LoadAsync("https://assets.tarkov.dev/killa-portrait.png");

            Assert.True(File.Exists(path));
            Assert.Equal(path, await new PictureRepository(folder, new HttpClient(handler)).LoadAsync("https://assets.tarkov.dev/killa-portrait.png"));
            Assert.Null(await pictures.LoadAsync("https://assets.tarkov.dev/missing.png"));
            Assert.Null(await pictures.LoadAsync("https://assets.tarkov.dev/../x.png"));
            Assert.Null(await pictures.LoadAsync("https://example.com/killa-portrait.png"));
            Assert.Null(await pictures.LoadAsync(null));
            Assert.Equal(2, handler.Requests);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private sealed class Handler : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            return Task.FromResult(new HttpResponseMessage(request.RequestUri!.AbsolutePath.Contains("missing") ? HttpStatusCode.NotFound : HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(new byte[] { 1, 2, 3 }),
            });
        }
    }
}
