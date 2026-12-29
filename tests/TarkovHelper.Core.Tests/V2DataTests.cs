using System.Net;
using System.Text.Json;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.Tests;

public class MapFloorTests
{
    // Trimmed from the real maps.json: a floor by height, one that only counts
    // inside a building, and labels with a rotation written as text.
    private const string MapsJson = """
        [ { "normalizedName": "streets", "maps": [ { "projection": "interactive", "transform": [1,0,1,0], "bounds": [[0,0],[1,1]],
            "svgPath": "x.svg", "svgLayer": "Ground_Level",
            "layers": [
              { "name": "3rd Floor", "svgLayer": "Third_Floor", "extents": [ { "height": [15, 20] } ] },
              { "name": "2nd Floor", "svgLayer": "Second_Floor", "extents": [ { "height": [10, 15] }, { "height": [5, 16], "bounds": [ [[-162, 222], [-190, 237.5], "accountant building"] ] } ] }
            ],
            "labels": [ { "position": [1, 2], "text": "A", "rotation": "-90", "size": 80 }, { "position": [1, 2], "text": "B" } ] } ] } ]
        """;

    private static MapCalibration Streets() => MapDataRepository.ParseInteractiveCalibrations(MapsJson)["streets"];

    [Theory]
    [InlineData(0, 0, 0, null)]
    [InlineData(0, 12, 0, "2nd Floor")]
    [InlineData(0, 7, 0, null)]
    [InlineData(-170, 7, 230, "2nd Floor")]
    [InlineData(-170, 15.5, 230, "2nd Floor")] // the building's own floor wins
    [InlineData(0, 15.5, 0, "3rd Floor")]
    public void SelectLayer_KnowsWhichBuildingItIsIn(float x, float y, float z, string? expected) =>
        Assert.Equal(expected, MapCoordinateTransform.SelectLayer(x, y, z, Streets())?.Name);

    [Fact]
    public void FloorsFromTop_PutsTheGroundBetweenTheFloorsAndTheCellar()
    {
        var map = new MapCalibration
        {
            HeightRange = new MapHeightExtent { MinHeight = 0, MaxHeight = 10 },
            Layers =
            {
                new MapLayer { Name = "2nd", Extents = { new MapHeightExtent { MinHeight = 4, MaxHeight = 8 } } },
                new MapLayer { Name = "Cellar", Extents = { new MapHeightExtent { MinHeight = -10000, MaxHeight = 0 } } },
                new MapLayer { Name = "3rd", Extents = { new MapHeightExtent { MinHeight = 8, MaxHeight = 10000 } } },
            },
        };

        Assert.Equal(new[] { "3rd", "2nd", null, "Cellar" }, map.FloorsFromTop().Select(f => f?.Name));
    }

    [Fact]
    public void Labels_KeepTheirRotationAndSize()
    {
        Assert.Equal((-90f, 80f), (Streets().Pois[0].RotationDegrees, Streets().Pois[0].Size));
        Assert.Equal((0f, 100f), (Streets().Pois[1].RotationDegrees, Streets().Pois[1].Size));
    }

    private const string Svg = """
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 10 10"><style>.a{}</style>
          <g id="Ground_Level"><g id="inner"/></g><g id="First_Floor"/><g id="Second_Floor"/><g id="Third_Floor"/></svg>
        """;

    [Fact]
    public void Extract_GroundIsEverythingThatIsNotAnotherFloor()
    {
        var ground = SvgFloors.Extract(Svg, Streets(), null)!;

        Assert.Contains("Ground_Level", ground);
        Assert.Contains("First_Floor", ground);
        Assert.DoesNotContain("Second_Floor", ground);
        Assert.Contains("<style", ground);
    }

    [Fact]
    public void Extract_OneFloor()
    {
        var floor = SvgFloors.Extract(Svg, Streets(), "Second_Floor")!;

        Assert.Contains("Second_Floor", floor);
        Assert.DoesNotContain("Ground_Level", floor);
        Assert.Contains("viewBox", floor);
        Assert.Null(SvgFloors.Extract(Svg, Streets(), "Basement"));
    }
}

public class ItemTradeTests
{
    private static JsonElement Json(string text) => JsonSerializer.Deserialize<JsonElement>(text);

    [Fact]
    public void BartersAndCrafts_BecomeTheSameThing()
    {
        var trades = JsonTarkovDevClient.ParseItemTrades(
            Json("""{ "data": [ { "trader": "t1", "minTraderLevel": 4, "taskUnlock": "q1", "requiredItems": [ { "item": "a", "count": 3 } ], "offeredItem": { "item": "b", "count": 1 } } ] }"""),
            Json("""{ "data": [ { "station": "s1", "level": 2, "duration": 11000, "requiredItems": [ { "item": "b", "count": 2 } ], "productItem": { "item": "c", "count": 5 } }, { "station": "s1" } ] }"""),
            new Dictionary<string, string> { ["t1"] = "Ragman" },
            new Dictionary<string, string> { ["s1"] = "Workbench" },
            new Dictionary<string, string> { ["q1"] = "Sew it Good" });

        Assert.Equal(2, trades.Count);
        Assert.Equal(("Ragman", 4, "Sew it Good", false), (trades[0].Source, trades[0].Level, trades[0].RequiredQuestName, trades[0].IsCraft));
        Assert.Equal(("Workbench", 2, 11000, 5), (trades[1].Source, trades[1].Level, trades[1].DurationSeconds, trades[1].Gives.Count));
        Assert.Equal(3, trades[0].Needs.Single().Count);
    }
}

public class QuestRewardTests
{
    [Fact]
    public void Rewards_AreReadable()
    {
        var tasks = JsonTarkovDevClient.ParseTasks(
            JsonSerializer.Deserialize<JsonElement>("""
                { "data": { "tasks": { "1": { "id": "1", "trader": "t", "experience": 3000, "finishRewards": {
                  "items": [ { "item": "rub", "count": 80000 } ], "traderStanding": [ { "trader": "t", "standing": 0.1 }, { "trader": "u", "standing": -0.02 } ],
                  "offerUnlock": [ { "item": "ammo", "trader": "t", "level": 2 } ] } }, "2": { "id": "2" } } } }
                """),
            new Dictionary<string, string>(),
            new Dictionary<string, string> { ["t"] = "Skier", ["u"] = "Prapor" },
            new Dictionary<string, string> { ["rub"] = "Roubles", ["ammo"] = "M855" });

        Assert.Equal(3000, tasks[0].Experience);
        Assert.Equal(
            new[] { "80,000x Roubles", "+0.1 standing with Skier", "-0.02 standing with Prapor", "Lets you buy M855 from Skier (level 2)" },
            tasks[0].Rewards);
        Assert.Empty(tasks[1].Rewards);
    }
}

public class KeyGuideTests
{
    [Fact]
    public void Build_JoinsDoorsAndQuests()
    {
        var locks = new List<LockedDoor> { new() { KeyId = "k1", KeyName = "Dorm 314" }, new() { KeyId = "k1", KeyName = "Dorm 314" } };
        var maps = new Dictionary<string, MapDetails>
        {
            ["factory"] = new() { Locks = locks },
            ["night-factory"] = new() { Locks = locks.Take(1).ToList() },
        };
        QuestTask Quest(string name, bool active, bool done = false) => new()
        {
            Id = name, Name = name, IsActive = active, IsComplete = done,
            Objectives = { new TaskObjective { RequiredKeys = { new List<Item> { new() { Id = "k2", Name = "Office" } } } } },
        };

        var keys = KeyGuide.Build(
            maps, new[] { Quest("Later", false), Quest("Now", true), Quest("Done", false, done: true) }, new Dictionary<string, ItemDetails>(), new());

        Assert.Equal(new[] { "Dorm 314", "Office" }, keys.Select(k => k.Name));
        Assert.Equal(2, keys[0].Doors["factory"]);
        Assert.Single(keys[0].Doors);
        Assert.Equal(new[] { "Now", "Later" }, keys[1].Quests);
        Assert.True(keys[1].IsNeededForActiveQuest);
    }
}

public sealed class MapImageRepositoryTests : IDisposable
{
    private sealed class Handler(Func<string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Requests;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Requests);
            return Task.FromResult(respond(request.RequestUri!.ToString()));
        }
    }

    private readonly string _folder = Directory.CreateTempSubdirectory().FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task Svg_IsDownloadedOnce()
    {
        var handler = new Handler(_ => new(HttpStatusCode.OK) { Content = new StringContent("<svg/>") });
        var repo = new MapImageRepository(_folder, new HttpClient(handler));
        var map = new MapCalibration { NormalizedName = "woods", SvgPath = "https://example.com/w.svg" };

        Assert.Equal("<svg/>", await repo.LoadSvgAsync(map));
        Assert.Equal("<svg/>", await repo.LoadSvgAsync(map));

        Assert.Equal(1, handler.Requests);
    }

    [Fact]
    public async Task Tiles_MissingOnesAreLeftOut()
    {
        var handler = new Handler(url => url.EndsWith("/1/0.png") ? new(HttpStatusCode.NotFound) : new(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[] { 1 }) });
        var repo = new MapImageRepository(_folder, new HttpClient(handler));
        var grid = new TileGrid(3, 0, 0, 1, 1, 0, 0, 512, 512);

        var tiles = await repo.LoadTilesAsync("lab", "https://example.com/{z}/{x}/{y}.png", "2nd", 3, grid);

        Assert.Equal(new[] { (0, 0), (0, 1), (1, 1) }, tiles.Keys.Order());
    }
}

public sealed class ItemPictureRepositoryTests : IDisposable
{
    private sealed class Handler(Func<string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> Asked { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            lock (Asked)
            {
                Asked.Add(Path.GetFileName(request.RequestUri!.LocalPath));
            }
            return Task.FromResult(respond(request.RequestUri!.ToString()));
        }
    }

    private readonly string _folder = Directory.CreateTempSubdirectory().FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task OnlyGetsWhatTheAppDoesNotComeWith_AndOnlyOnce()
    {
        var shipped = Directory.CreateDirectory(Path.Combine(_folder, "shipped")).FullName;
        File.WriteAllText(Path.Combine(shipped, "old.webp"), "x");
        var handler = new Handler(url => url.Contains("none")
            ? new(HttpStatusCode.NotFound)
            : new(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[] { 1 }) });
        var repo = new ItemPictureRepository(_folder, shipped, new HttpClient(handler));

        for (var i = 0; i < 2; i++)
        {
            var got = await repo.DownloadMissingAsync(new[] { "old", "new", "none", "../bad" });

            Assert.Equal(new[] { "new" }, got);
            Assert.True(File.Exists(repo.PathOf("new")));
        }
        Assert.Equal(new[] { "new-grid-image.webp", "none-grid-image.webp" }, handler.Asked.Order());
    }

    [Fact]
    public async Task NoInternet_IsNotRememberedAsNoPicture()
    {
        var isOnline = false;
        var handler = new Handler(_ => isOnline
            ? new(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[] { 1 }) }
            : throw new HttpRequestException());
        var repo = new ItemPictureRepository(_folder, _folder, new HttpClient(handler));

        Assert.Empty(await repo.DownloadMissingAsync(new[] { "new" }));
        isOnline = true;
        Assert.Single(await repo.DownloadMissingAsync(new[] { "new" }));
    }
}
