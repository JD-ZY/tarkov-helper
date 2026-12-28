using System.Net;
using System.Text;
using System.Text.Json;
using TarkovHelper.Core;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.Tests;

// Fake HttpMessageHandler routes by URL substring so a single handler can
// serve the multiple endpoints GetHideoutStationsAsync fetches
// (hideout, hideout_en, traders, traders_en, items, items_en).
file class FakeHandler : HttpMessageHandler
{
    private readonly Func<string, HttpResponseMessage> _responder;
    public int CallCount { get; private set; }

    public FakeHandler(Func<string, HttpResponseMessage> responder) => _responder = responder;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        CallCount++;
        return Task.FromResult(_responder(request.RequestUri!.ToString()));
    }
}

public class HideoutRepositoryTests : IDisposable
{
    private readonly string _tempDir;

    public HideoutRepositoryTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "TarkovHelperHideoutTests_" + Guid.NewGuid());
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private static HttpResponseMessage JsonResponse(object payload) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
    };

    private static JsonTarkovDevClient MakeClientWithOneStation()
    {
        var handler = new FakeHandler(url =>
        {
            if (url.Contains("/hideout_en"))
            {
                return JsonResponse(new { data = new Dictionary<string, string> { ["hideout_area_1_name"] = "Vents" } });
            }
            if (url.Contains("/hideout"))
            {
                return JsonResponse(new
                {
                    data = new Dictionary<string, object>
                    {
                        ["station1"] = new
                        {
                            id = "station1",
                            name = "hideout_area_1_name",
                            normalizedName = "vents",
                            levels = new[] { new { level = 1 } },
                        },
                    },
                });
            }
            // traders/traders_en/items/items_en - empty is fine for this test.
            return JsonResponse(new { data = new Dictionary<string, object>() });
        });

        return new JsonTarkovDevClient(new HttpClient(handler));
    }

    [Fact]
    public async Task FirstLoad_FetchesAndWritesCache()
    {
        var client = MakeClientWithOneStation();
        var repo = new HideoutRepository(client, _tempDir);

        var stations = await repo.LoadStationsAsync(GameMode.Regular);

        Assert.Single(stations);
        Assert.Equal("Vents", stations[0].Name);
        Assert.True(File.Exists(Path.Combine(_tempDir, "hideout-cache.json")));
    }

    [Fact]
    public async Task SecondLoad_UsesCacheWithoutRefetching()
    {
        var handler = new FakeHandler(url =>
        {
            if (url.Contains("/hideout_en"))
            {
                return JsonResponse(new { data = new Dictionary<string, string> { ["hideout_area_1_name"] = "Vents" } });
            }
            if (url.Contains("/hideout"))
            {
                return JsonResponse(new
                {
                    data = new Dictionary<string, object>
                    {
                        ["station1"] = new { id = "station1", name = "hideout_area_1_name", normalizedName = "vents", levels = Array.Empty<object>() },
                    },
                });
            }
            return JsonResponse(new { data = new Dictionary<string, object>() });
        });
        var client = new JsonTarkovDevClient(new HttpClient(handler));
        var repo = new HideoutRepository(client, _tempDir);

        await repo.LoadStationsAsync(GameMode.Regular);
        var callCountAfterFirst = handler.CallCount;
        await repo.LoadStationsAsync(GameMode.Regular);

        Assert.Equal(callCountAfterFirst, handler.CallCount);
    }

    [Fact]
    public async Task SetStationLevel_PersistsAcrossRepositoryInstances()
    {
        var client = MakeClientWithOneStation();

        var repo1 = new HideoutRepository(client, _tempDir);
        await repo1.LoadStationsAsync(GameMode.Regular);
        repo1.SetStationLevel("station1", 2, GameMode.Regular);

        var repo2 = new HideoutRepository(client, _tempDir);
        var stations = await repo2.LoadStationsAsync(GameMode.Regular);

        Assert.Equal(2, stations.Single().CurrentLevel);
    }

    [Fact]
    public async Task DefaultLevel_IsZeroWhenNeverSet()
    {
        var client = MakeClientWithOneStation();
        var repo = new HideoutRepository(client, _tempDir);

        var stations = await repo.LoadStationsAsync(GameMode.Regular);

        Assert.Equal(0, stations.Single().CurrentLevel);
    }

    [Fact]
    public async Task SetStationLevel_ToZero_RemovesEntryRatherThanStoringZero()
    {
        var client = MakeClientWithOneStation();
        var repo = new HideoutRepository(client, _tempDir);
        await repo.LoadStationsAsync(GameMode.Regular);

        repo.SetStationLevel("station1", 3, GameMode.Regular);
        repo.SetStationLevel("station1", 0, GameMode.Regular);

        var repo2 = new HideoutRepository(client, _tempDir);
        var stations = await repo2.LoadStationsAsync(GameMode.Regular);

        Assert.Equal(0, stations.Single().CurrentLevel);
    }

    private async Task<int> LevelIn(GameMode mode) =>
        (await new HideoutRepository(MakeClientWithOneStation(), _tempDir).LoadStationsAsync(mode)).Single().CurrentLevel;

    private string LevelsFile(string suffix = "") => Path.Combine(_tempDir, $"hideout-levels{suffix}.json");

    [Fact]
    public async Task Levels_AreSeparateForEachCharacter()
    {
        var repo = new HideoutRepository(MakeClientWithOneStation(), _tempDir);
        repo.SetStationLevel("station1", 1, GameMode.Regular);
        repo.SetStationLevel("station1", 2, GameMode.Pve);
        repo.SetStationLevel("station1", 3, GameMode.PvpSeason);

        Assert.Equal(1, await LevelIn(GameMode.Regular));
        Assert.Equal(2, await LevelIn(GameMode.Pve));
        Assert.Equal(3, await LevelIn(GameMode.PvpSeason));
    }

    // Installs from before levels were separate per character.
    [Fact]
    public async Task UpgradingSharedLevels_ClearsOnlyCharactersCreatedAfterTheyWereEntered()
    {
        Directory.CreateDirectory(_tempDir);
        File.WriteAllText(LevelsFile(), "{\"station1\": 2}");
        File.SetLastWriteTime(LevelsFile(), new DateTime(2026, 10, 1));

        var repo = new HideoutRepository(MakeClientWithOneStation(), _tempDir);
        Assert.False(repo.StartNewCharacter(GameMode.Pve, new DateTime(2026, 4, 15)));
        Assert.True(repo.StartNewCharacter(GameMode.PvpSeason, new DateTime(2026, 12, 28, 15, 5, 26)));

        Assert.Equal(2, await LevelIn(GameMode.Regular));
        Assert.Equal(2, await LevelIn(GameMode.Pve));
        Assert.Equal(0, await LevelIn(GameMode.PvpSeason));
        Assert.Contains("2", File.ReadAllText(LevelsFile("-season.before-20261228-150526")));
    }

    [Fact]
    public async Task LevelsEnteredSinceTheReset_SurviveSeeingItInTheLogsAgain()
    {
        var created = DateTime.Now.AddHours(-1);
        var repo = new HideoutRepository(MakeClientWithOneStation(), _tempDir);
        repo.SetStationLevel("station1", 2, GameMode.PvpSeason);

        Assert.False(repo.StartNewCharacter(GameMode.PvpSeason, created));

        Assert.Equal(2, await LevelIn(GameMode.PvpSeason));
    }

    // Levels first entered after upgrading belong to one character only.
    [Fact]
    public async Task LevelsEnteredForPvp_AreNotCopiedToOtherModesOnTheNextLaunch()
    {
        new HideoutRepository(MakeClientWithOneStation(), _tempDir).SetStationLevel("station1", 2, GameMode.Regular);

        Assert.Equal(0, await LevelIn(GameMode.Pve));
        Assert.Equal(0, await LevelIn(GameMode.PvpSeason));
    }

    [Fact]
    public async Task ExpiredCache_IsRefetched_AndKeepsPlayersLevels()
    {
        var client = MakeClientWithOneStation();
        var repo = new HideoutRepository(client, _tempDir);
        await repo.LoadStationsAsync(GameMode.Regular);
        repo.SetStationLevel("station1", 1, GameMode.Regular);

        var cachePath = Path.Combine(_tempDir, "hideout-cache.json");
        File.SetLastWriteTimeUtc(cachePath, DateTime.UtcNow - TimeSpan.FromDays(2));
        var stations = await repo.LoadStationsAsync(GameMode.Regular);

        Assert.Equal(1, stations.Single().CurrentLevel);
        Assert.True(DateTime.UtcNow - File.GetLastWriteTimeUtc(cachePath) < TimeSpan.FromHours(1));
    }
}
