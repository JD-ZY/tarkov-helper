using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.Tests;

public class QuestRouteTests
{
    private const string Map = "customs";
    private static readonly MapPoint Origin = new() { X = 0, Z = 0 };
    private static readonly HashSet<string> Nothing = new();

    private static ObjectiveZone At(float x, float z, string map = Map) => new() { X = x, Z = z, MapNormalizedName = map };

    private static TaskObjective Step(string id, string type, params ObjectiveZone[] zones) => new()
    {
        Id = id,
        Type = type,
        Description = id,
        Zones = zones.ToList(),
        Maps = zones.Select(z => z.MapNormalizedName!).DefaultIfEmpty(Map).Distinct().Select(m => new GameMap { NormalizedName = m }).ToList(),
    };

    private static QuestTask Quest(string id, params TaskObjective[] steps) =>
        new() { Id = id, Name = id, IsActive = true, Objectives = steps.ToList() };

    private static MapExtract Extract(string name, float x, float z) => new() { Name = name, Faction = "pmc", X = x, Z = z };

    private static QuestRoute Build(IEnumerable<QuestTask> tasks, IReadOnlySet<string>? carried = null, MapPoint? start = null,
        MapExtract[]? extracts = null, HazardZone[]? hazards = null) =>
        QuestRoutePlanner.Build(tasks, Map, carried ?? Nothing, start ?? Origin, extracts ?? Array.Empty<MapExtract>(), hazards ?? Array.Empty<HazardZone>());

    private static string[] Order(QuestRoute route) => route.Stops.SelectMany(s => s.Steps).Select(s => s.Objective.Id!).ToArray();

    [Fact]
    public void Stops_AreInWalkingOrderAndEndAtAnExtract()
    {
        var route = Build(
            new[] { Quest("a", Step("far", "visit", At(300, 0)), Step("near", "visit", At(100, 0))), Quest("b", Step("middle", "visit", At(200, 0))) },
            extracts: new[] { Extract("Behind", -50, 0), Extract("Beyond", 400, 0) });

        Assert.Equal(new[] { "near", "middle", "far" }, Order(route));
        Assert.Equal("Beyond", route.Extract!.Name);
        Assert.Equal(400, route.TotalMetres);
    }

    [Fact]
    public void OnlyStepsOfActiveQuestsOnThisMapAreIncluded()
    {
        var done = Step("done", "visit", At(1, 1));
        done.IsComplete = true;
        var optional = Step("optional", "visit", At(1, 1));
        optional.Optional = true;
        var inactive = Quest("inactive", Step("x", "visit", At(1, 1)));
        inactive.IsActive = false;

        var route = Build(new[] { Quest("a", done, optional, Step("elsewhere", "visit", At(1, 1, "woods"))), inactive });

        Assert.Empty(route.Stops);
        Assert.Null(route.Extract);
    }

    [Fact]
    public void StepBehindALockedDoor_NeedsEveryKey()
    {
        var step = Step("room", "visit", At(100, 0));
        step.RequiredKeys = new()
        {
            new() { new() { Id = "k2", Name = "Key B" }, new() { Id = "k1", Name = "Key A" } },
            new() { new() { Id = "k3", Name = "Key C" } },
        };
        var quests = new[] { Quest("a", step) };

        var without = Build(quests);
        Assert.Empty(without.Stops);
        Assert.Equal(new[] { "Key B or Key A", "Key C" }, without.Needs.Select(n => n.Text));
        Assert.All(without.Needs, n => Assert.True(n.IsKey && !n.IsCarried));

        Assert.Empty(Build(quests, new HashSet<string> { without.Needs[0].Id }).Stops);

        var with = Build(quests, without.Needs.Select(n => n.Id).ToHashSet());
        Assert.Equal(new[] { "room" }, Order(with));
        Assert.All(with.Needs, n => Assert.True(n.IsCarried));
    }

    [Fact]
    public void ItemsToStash_AreTickedPerStep()
    {
        TaskObjective Mark(string id, float x)
        {
            var step = Step(id, "mark", At(x, 0));
            step.MarkerItem = new() { Id = "ms2000", Name = "MS2000 Marker" };
            return step;
        }
        var quests = new[] { Quest("a", Mark("first", 100), Mark("second", 200)) };

        var needs = Build(quests).Needs;
        Assert.Equal(2, needs.Count);

        // Only one marker on them, kept for the second.
        Assert.Equal(new[] { "second" }, Order(Build(quests, new HashSet<string> { needs[1].Id })));
    }

    private static TaskObjective QuestItemStep(string id, string type, ObjectiveZone zone)
    {
        var step = Step(id, type, zone);
        step.QuestItemId = "package";
        return step;
    }

    [Fact]
    public void QuestItem_IsFoundBeforeItIsStashed()
    {
        // The stash is right next to the player, the find further on.
        var quest = Quest("a", QuestItemStep("stash", "plantQuestItem", At(10, 0)), QuestItemStep("find", "findQuestItem", At(200, 0)));

        var route = Build(new[] { quest });

        Assert.Equal(new[] { "find", "stash" }, Order(route));
        Assert.Empty(route.Needs);
    }

    [Fact]
    public void QuestItem_FromAnotherMap_CantBeStashedYet()
    {
        var find = QuestItemStep("find", "findQuestItem", At(0, 0, "woods"));
        var quest = Quest("a", find, QuestItemStep("stash", "plantQuestItem", At(10, 0)));

        var route = Build(new[] { quest });
        Assert.Empty(route.Stops);
        Assert.Contains("First: find", Assert.Single(route.NotYet));

        find.IsComplete = true;
        Assert.Equal(new[] { "stash" }, Order(Build(new[] { quest })));
    }

    [Fact]
    public void QuestItem_LockedAway_LeavesOutTheStashToo()
    {
        var find = QuestItemStep("find", "findQuestItem", At(100, 0));
        find.RequiredKeys = new() { new() { new() { Id = "k", Name = "Key" } } };

        Assert.Empty(Build(new[] { Quest("a", find, QuestItemStep("stash", "plantQuestItem", At(10, 0))) }).Stops);
    }

    [Fact]
    public void AnyOfSeveralPlaces_UsesTheHandiest()
    {
        var route = Build(
            new[] { Quest("a", Step("any", "visit", At(-300, 0), At(0, 300), At(150, 10))) }, extracts: new[] { Extract("Exit", 300, 0) });

        Assert.Equal(150, Assert.Single(route.Stops).Place.X);
        Assert.Equal(3, route.Stops[0].Steps[0].PlaceCount);
    }

    [Fact]
    public void Kills_HaveNoSetPlace()
    {
        var route = Build(new[] { Quest("a", Step("kill", "shoot", At(5, 5)), Step("anywhere", "findItem")) });

        Assert.Empty(route.Stops);
        Assert.Equal(new[] { "a: kill", "a: anywhere" }, route.NoSetPlace);
    }

    [Fact]
    public void StepsInTheSameSpot_AreOneStop()
    {
        var route = Build(new[] { Quest("a", Step("one", "visit", At(100, 0))), Quest("b", Step("two", "visit", At(105, 5))) });

        Assert.Equal(2, Assert.Single(route.Stops).Steps.Count);
        Assert.Equal(100, route.TotalMetres, tolerance: 6);
    }

    [Fact]
    public void LegsAcrossAMinefield_AreFlagged()
    {
        HazardZone Zone(string type) => new()
        {
            Type = type,
            Outline = new() { new() { X = 40, Z = -10 }, new() { X = 60, Z = -10 }, new() { X = 60, Z = 10 }, new() { X = 40, Z = 10 } },
        };
        var quests = new[] { Quest("a", Step("one", "visit", At(100, 0)), Step("two", "visit", At(200, 0))) };

        Assert.Equal(new[] { true, false }, Build(quests, hazards: new[] { Zone("minefield") }).Stops.Select(s => s.HasMines));
        Assert.DoesNotContain(Build(quests, hazards: new[] { Zone("sniper") }).Stops, s => s.HasMines);
    }

    [Fact]
    public void WithoutAStart_BeginsAtTheFirstStop()
    {
        var route = QuestRoutePlanner.Build(
            new[] { Quest("a", Step("one", "visit", At(100, 0)), Step("two", "visit", At(200, 0))) },
            Map, Nothing, null, new[] { Extract("Exit", 90, 0) }, Array.Empty<HazardZone>());

        Assert.Equal(new[] { "two", "one" }, Order(route));
        Assert.Equal(110, route.TotalMetres);
    }

    // Against trying every order of 7 random steps.
    [Fact]
    public void Route_IsHardlyEverLongerThanTheShortestPossible()
    {
        var random = new Random(1);
        var longer = 0;
        for (var round = 0; round < 60; round++)
        {
            float Next() => random.Next(-500, 500);
            var places = Enumerable.Range(0, 7).Select(_ => (X: Next(), Z: Next())).ToArray();
            var exit = Extract("Exit", Next(), Next());
            var route = Build(places.Select((p, i) => Quest($"q{i}", Step($"s{i}", "visit", At(p.X, p.Z)))).ToList(), extracts: new[] { exit });

            var shortest = Permutations(places).Min(order =>
            {
                var path = order.Prepend((0f, 0f)).Append((exit.X, exit.Z)).ToArray();
                return path.Zip(path.Skip(1)).Sum(l => Math.Sqrt(Math.Pow(l.First.Item1 - l.Second.Item1, 2) + Math.Pow(l.First.Item2 - l.Second.Item2, 2)));
            });
            Assert.True(route.TotalMetres < shortest * 1.1 + 25, $"{route.TotalMetres} against {shortest}");
            longer += route.TotalMetres > shortest * 1.01 + 10 ? 1 : 0;
        }

        Assert.True(longer <= 6, $"{longer} of 60 were longer");
    }

    private static IEnumerable<IEnumerable<T>> Permutations<T>(IReadOnlyList<T> items) =>
        items.Count == 0
            ? new[] { Enumerable.Empty<T>() }
            : items.SelectMany((item, i) => Permutations(items.Where((_, j) => j != i).ToList()).Select(rest => rest.Prepend(item)));

    [Fact]
    public void OrdinaryExtracts_LeaveOutOnesWithConditions()
    {
        MapExtract With(string name, Action<MapExtract> change)
        {
            var extract = Extract(name, 0, 0);
            change(extract);
            return extract;
        }

        var extracts = new[]
        {
            Extract("ZB-1011", 0, 0), Extract("Boiler Room Basement (Co-op)", 0, 0), Extract("Railroad Passage (Flare)", 0, 0),
            Extract("UN Dorms V-Ex", 0, 0), With("Paid", e => e.IsPaid = true), With("Item", e => e.RequiredItemName = "Note"),
            With("Scav", e => e.Faction = "scav"),
        };

        Assert.Equal(new[] { "ZB-1011" }, QuestRoutePlanner.OrdinaryPmcExtracts(extracts).Select(e => e.Name));
    }

    [Fact]
    public void RaidKit_KeepsKeysButNotItemsAfterARaid_PerCharacter()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var kit = new RaidKitRepository(folder);
            kit.SetCarried("key:a", true, GameMode.PvpSeason);
            kit.SetCarried("item:b", true, GameMode.PvpSeason);
            Assert.Empty(kit.Load(GameMode.Regular));

            Assert.Equal(new[] { "key:a" }, kit.ForgetItems(GameMode.PvpSeason));
            Assert.Equal(new[] { "key:a" }, new RaidKitRepository(folder).Load(GameMode.PvpSeason));
            Assert.Empty(kit.SetCarried("key:a", false, GameMode.PvpSeason));

            kit.SetCarried("key:a", true, GameMode.PvpSeason);
            Assert.True(kit.StartNewCharacter(GameMode.PvpSeason, DateTime.Now.AddMinutes(1)));
            Assert.Empty(kit.Load(GameMode.PvpSeason));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void PmcSpawns_AreGroupedPerSquad()
    {
        var spots = new[] { (0, 0), (5, 5), (3, 1), (300, 0), (305, 5) }.Select(p => new MapPoint { X = p.Item1, Z = p.Item2 });

        var groups = PmcSpawns.Group(spots);

        Assert.Equal(2, groups.Count);
        Assert.Same(groups[1], PmcSpawns.FindOwn(groups, new MapPoint { X = 290, Z = 20 }));
        Assert.Null(PmcSpawns.FindOwn(groups, new MapPoint { X = 150, Z = 0 }));
    }
}
