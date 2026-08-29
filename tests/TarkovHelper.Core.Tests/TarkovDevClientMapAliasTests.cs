using System.Net;
using System.Text;
using TarkovHelper.Core;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.Tests;

file class FakeHandler : HttpMessageHandler
{
    private readonly string _body;

    public FakeHandler(string body) => _body = body;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(_body, Encoding.UTF8, "application/json"),
        };
        return Task.FromResult(response);
    }
}

// Same real bug JsonTarkovDevClientMapAliasTests covers for the JSON
// fallback client (see that file's comments), but for TarkovDevClient -
// the GraphQL primary path, tried first by QuestRepository. Ground Zero
// and Factory each have extra tarkov.dev map entries (by player-level
// bracket / time of day) beyond the one calibrated/displayable map, so
// objective zones tagged with those variant normalizedNames must be
// aliased back to the base map or their markers never render - this was
// fixed for the JSON fallback client but missed here, meaning anyone
// whose install successfully reaches the GraphQL API (the common case)
// still silently lost markers for the affected quests.
public class TarkovDevClientMapAliasTests
{
    private static string TasksBody(string mapNormalizedName) => $$"""
        {
          "data": {
            "tasks": [
              {
                "id": "task1",
                "trader": { "name": "t1" },
                "objectives": [
                  {
                    "id": "obj1",
                    "type": "visit",
                    "description": "obj1",
                    "zones": [
                      { "map": { "normalizedName": "{{mapNormalizedName}}" }, "position": { "x": 10, "z": 20 } }
                    ]
                  }
                ]
              }
            ]
          }
        }
        """;

    [Fact]
    public async Task GroundZeroHighLevelVariant_ZoneMatchesBaseGroundZeroAfterAliasing()
    {
        var client = new TarkovDevClient(new HttpClient(new FakeHandler(TasksBody("ground-zero-21"))));

        var tasks = await client.GetTasksAsync();
        var task = tasks.Single();
        task.IsActive = true;

        var markers = ObjectiveMarkerFactory.BuildForMap(new[] { task }, "ground-zero");

        Assert.Single(markers);
    }

    [Fact]
    public async Task GroundZeroTutorialVariant_ZoneMatchesBaseGroundZeroAfterAliasing()
    {
        var client = new TarkovDevClient(new HttpClient(new FakeHandler(TasksBody("ground-zero-tutorial"))));

        var tasks = await client.GetTasksAsync();
        var task = tasks.Single();
        task.IsActive = true;

        var markers = ObjectiveMarkerFactory.BuildForMap(new[] { task }, "ground-zero");

        Assert.Single(markers);
    }

    [Fact]
    public async Task NightFactoryVariant_ZoneMatchesBaseFactoryAfterAliasing()
    {
        var client = new TarkovDevClient(new HttpClient(new FakeHandler(TasksBody("night-factory"))));

        var tasks = await client.GetTasksAsync();
        var task = tasks.Single();
        task.IsActive = true;

        var markers = ObjectiveMarkerFactory.BuildForMap(new[] { task }, "factory");

        Assert.Single(markers);
    }

    [Fact]
    public async Task UnrelatedMap_UnaffectedByAliasing()
    {
        var client = new TarkovDevClient(new HttpClient(new FakeHandler(TasksBody("customs"))));

        var tasks = await client.GetTasksAsync();
        var task = tasks.Single();
        task.IsActive = true;

        var markers = ObjectiveMarkerFactory.BuildForMap(new[] { task }, "customs");

        Assert.Single(markers);
    }
}
