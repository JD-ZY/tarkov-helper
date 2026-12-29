using System.Net;
using System.Text.Json;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.Tests;

// PvP Season has data of its own, which used to be PvP's.
public class SeasonDataTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"season-{Guid.NewGuid():N}");
    private readonly List<string> _requests = new();
    private bool _isNormalPvpDown;

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    // Trimmed from json.tarkov.dev's real responses: 205 is in euros.
    private const string SeasonItems = """
        { "data": { "fleaMarket": { "allowedCurrencies": ["EUR"], "minPlayerLevel": 1, "sellOfferFeeRate": 0.07, "sellRequirementFeeRate": 0.07 },
          "items": {
            "569668774bdc2da2298b4568": { "id": "569668774bdc2da2298b4568", "basePrice": 127 },
            "peq": { "id": "peq", "basePrice": 19137, "avg24hPrice": 205 },
            "gpu": { "id": "gpu", "basePrice": 198000 },
            "bound": { "id": "bound", "basePrice": 100 } } } }
        """;

    private const string NormalItems = """
        { "data": { "fleaMarket": { "allowedCurrencies": [], "minPlayerLevel": 15, "sellOfferFeeRate": 0.05, "sellRequirementFeeRate": 0.05 },
          "items": {
            "peq": { "id": "peq", "basePrice": 19137, "avg24hPrice": 20040 },
            "gpu": { "id": "gpu", "basePrice": 198000, "avg24hPrice": 185485 },
            "bound": { "id": "bound", "basePrice": 100 } } } }
        """;

    private JsonTarkovDevClient Client() => new(new HttpClient(new Handler(url =>
    {
        lock (_requests)
        {
            _requests.Add(url);
        }
        if (_isNormalPvpDown && url.Contains("/regular/"))
        {
            return new HttpResponseMessage(HttpStatusCode.InternalServerError);
        }
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                url.EndsWith("/pvp-season/items") ? SeasonItems
                : url.EndsWith("/regular/items") ? NormalItems
                : url.EndsWith("/maps") ? """{ "data": { "maps": { "m": { "normalizedName": "customs", "extracts": [] } } } }"""
                : """{ "data": {} }"""),
        };
    })));

    [Fact]
    public async Task FleaPrices_AreConvertedFromEuros()
    {
        var items = await new ItemRepository(Client(), _folder).LoadAsync(GameMode.PvpSeason);

        Assert.Equal((205, 205 * 127, (int?)null), (items["peq"].FleaPriceEuros!.Value, items["peq"].FleaPriceRub!.Value, items["peq"].NormalFleaPriceRub));
        Assert.Equal(ItemValue.FleaFee(19137, 205 * 127, 0.07, 0.07), items["peq"].FleaFeeRub);
        Assert.Equal(1, items["peq"].MinFleaLevel);
    }

    [Fact]
    public async Task NormalPrices_AreOnlyEverShownAsSuch()
    {
        var items = await new ItemRepository(Client(), _folder).LoadAsync(GameMode.PvpSeason);

        Assert.Null(items["gpu"].FleaPriceRub);
        Assert.Equal(185485, items["gpu"].NormalFleaPriceRub);
        Assert.StartsWith("No season flea price is known yet. In normal PvP", ItemValue.Describe(items["gpu"], 20, false));
        Assert.Empty(ItemValue.Describe(items["bound"], 20, false));
    }

    [Fact]
    public async Task SeasonItems_LoadWithoutNormalPrices()
    {
        _isNormalPvpDown = true;

        var items = await new ItemRepository(Client(), _folder).LoadAsync(GameMode.PvpSeason);

        Assert.Equal(205, items["peq"].FleaPriceEuros);
        Assert.Null(items["gpu"].NormalFleaPriceRub);
    }

    [Fact]
    public async Task NormalPvp_StaysInRoubles()
    {
        var items = await new ItemRepository(Client(), _folder).LoadAsync(GameMode.Regular);

        Assert.Equal((20040, (int?)null), (items["peq"].FleaPriceRub!.Value, items["peq"].FleaPriceEuros));
        Assert.DoesNotContain(_requests, r => r.Contains("pvp-season"));
    }

    [Fact]
    public async Task EachMode_HasItsOwnFile()
    {
        var client = Client();
        var maps = new MapDetailsRepository(client, _folder);
        var extracts = new ExtractRepository(client, _folder);
        foreach (var mode in Enum.GetValues<GameMode>())
        {
            await maps.LoadAsync(mode);
            await extracts.LoadExtractsAsync(mode);
        }

        Assert.Equal(
            new[]
            {
                "extracts-cache-pve.json", "extracts-cache-season.json", "extracts-cache.json",
                "map-details-cache-pve.json", "map-details-cache-season.json", "map-details-cache.json",
            },
            Directory.GetFiles(_folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Contains(_requests, r => r.EndsWith("/pvp-season/maps"));
    }

    // One like this kept every PvE quest from loading.
    [Fact]
    public void BlankNumbers_DoNotStopQuestsFromLoading()
    {
        const string json = """
            { "data": { "tasks": {
              "a": { "id": "a", "name": "a", "experience": null, "minPlayerLevel": null, "objectives": [{ "id": "o", "type": "visit", "count": null, "optional": null }] },
              "b": { "id": "b", "name": "b", "experience": 100, "minPlayerLevel": 5 } } } }
            """;
        var none = new Dictionary<string, string>();

        var tasks = JsonTarkovDevClient.ParseTasks(JsonSerializer.Deserialize<JsonElement>(json), none, none, none, none);

        Assert.Equal(new[] { ("a", (int?)null), ("b", 5) }, tasks.Select(t => (t.Id!, t.MinPlayerLevel)));
    }

    [Fact]
    public void Soldiers_AreOneEntry()
    {
        const string json = """
            { "data": { "maps": { "m": { "normalizedName": "customs", "raidDuration": 35, "bosses": [
              { "mob": "untarPatrolman", "spawnChance": 1, "spawnTime": -1, "spawnLocations": [{ "spawnKey": "ZoneCrossRoad", "chance": 1, "positions": [{ "x": 1, "z": 2 }] }] },
              { "mob": "untarSecurity", "spawnChance": 1, "spawnTime": -1, "spawnLocations": [{ "spawnKey": "ZoneCustoms", "chance": 1, "positions": [{ "x": 3, "z": 4 }] }] },
              { "mob": "untarQRF", "spawnChance": 1, "spawnTime": 9999, "spawnLocations": [{ "spawnKey": "ZoneDormitory", "chance": 1, "positions": [{ "x": 5, "z": 6 }] }] },
              { "mob": "gifter", "spawnChance": 1, "spawnTime": -1 },
              { "mob": "bossBully", "spawnChance": 0.3, "spawnTime": -1 }] } } } }
            """;

        var bosses = JsonTarkovDevClient.ParseMapDetails(
            JsonSerializer.Deserialize<JsonElement>(json), new Dictionary<string, string> { ["bossBully"] = "Reshala" })["customs"].Bosses;

        Assert.Equal(new[] { ("UNTAR soldiers", 1.0, false), ("Reshala", 0.3, false) }, bosses.Select(b => (b.Name, b.Chance, b.IsTriggered)));
        Assert.Equal(new[] { "ZoneCrossRoad", "ZoneCustoms" }, bosses[0].Locations.Select(l => l.Zone));
    }

    [Fact]
    public void BossArea_SplitsOffStraySpotsAndJoinsChains()
    {
        var spots = new[] { 0, 160, 700, 80 }.Select(x => new MapPoint { X = x }).ToList();

        Assert.Equal(new[] { 1, 3 }, BossLocation.Split(spots).Select(a => a.Count).Order());

        // Not far enough apart to matter.
        Assert.Single(BossLocation.Split(new[] { new MapPoint { X = 0 }, new MapPoint { X = 290 } }));
    }

    private sealed class Handler(Func<string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(respond(request.RequestUri!.ToString()));
    }
}
