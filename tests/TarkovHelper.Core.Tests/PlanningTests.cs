using System.Text.Json;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.Tests;

// The features that tell a player what to do next: keep list, raid plan,
// ammo advice, and the data they're built from.
public class PlanningTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "TarkovHelperPlanningTests_" + Guid.NewGuid());

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private static Item MakeItem(string id) => new() { Id = id, Name = id };

    private static TaskObjective Objective(string type, int count = 1, bool fir = false, params string[] items) =>
        new() { Type = type, Description = type, Count = count, FoundInRaid = fir, Items = items.Select(MakeItem).ToList() };

    private static QuestTask Quest(string name, params TaskObjective[] objectives) =>
        new() { Id = name, Name = name, Trader = new Trader { Name = "Prapor" }, Objectives = objectives.ToList() };

    private static HideoutStation Station(int currentLevel, params (string Item, int Count, bool Fir)[] perLevel) => new()
    {
        Id = "station",
        Name = "Workbench",
        CurrentLevel = currentLevel,
        Levels = perLevel.Select((r, i) => new HideoutLevel
        {
            Level = i + 1,
            ItemRequirements = { new HideoutItemRequirement { Item = MakeItem(r.Item), Count = r.Count, FoundInRaid = r.Fir } },
        }).ToList(),
    };

    private static List<KeepListEntry> Build(QuestTask[] quests, HideoutStation[]? stations = null, bool onlySoon = false) =>
        KeepList.Build(quests, stations ?? Array.Empty<HideoutStation>(), new PlayerCharacter(), onlySoon);

    // The data lists "find 3 in raid" and "hand over 3" separately; they're
    // the same 3 items.
    [Fact]
    public void KeepList_CountsFindAndHandOverOnce()
    {
        var entry = Assert.Single(Build(new[]
        {
            Quest("q", Objective("findItem", 3, fir: true, "salewa"), Objective("giveItem", 3, fir: true, "salewa")),
        }));

        Assert.Equal(3, entry.Count);
        Assert.Equal(3, entry.FoundInRaidCount);
    }

    [Fact]
    public void KeepList_AddsUpQuestsAndUnbuiltHideoutLevels()
    {
        var entry = Assert.Single(Build(
            new[] { Quest("q", Objective("giveItem", 2, fir: true, "bolts")) },
            new[] { Station(currentLevel: 1, ("bolts", 100, false), ("bolts", 5, false), ("bolts", 7, true)) }));

        Assert.Equal(2 + 5 + 7, entry.Count);
        Assert.Equal(2 + 7, entry.FoundInRaidCount);
        Assert.Equal(new[] { "5x Workbench 2", "7x Workbench 3" }, entry.Hideout);
    }

    [Fact]
    public void KeepList_LeavesOutFinishedQuestsOptionalHintsMoneyAndSellAnything()
    {
        var done = Quest("done", Objective("giveItem", 1, false, "a"));
        done.IsComplete = true;
        var hint = Objective("findItem", 1, false, "b");
        hint.Optional = true;

        Assert.Empty(Build(new[]
        {
            done,
            Quest("hint", hint),
            Quest("money", Objective("giveItem", 1000, false, "5449016a4bdc2d6f028b456f")),
            Quest("anything", Objective("sellItem", 1, false, Enumerable.Range(0, 51).Select(i => $"x{i}").ToArray())),
        }));
    }

    [Fact]
    public void KeepList_ShowsAChoiceOfItemsAsOneEntry()
    {
        var entry = Assert.Single(Build(new[] { Quest("q", Objective("giveItem", 5, false, "a", "b")) }));

        Assert.Equal("Any of: a / b", entry.Name);
        Assert.Equal(5, entry.Count);
    }

    [Fact]
    public void KeepList_NeedsAKeyOnlyOnce()
    {
        var first = Objective("visit");
        first.RequiredKeys.Add(new List<Item> { MakeItem("key") });
        var second = Objective("visit");
        second.RequiredKeys.Add(new List<Item> { MakeItem("key") });

        var entry = Assert.Single(Build(new[] { Quest("q1", first), Quest("q2", second) }));

        Assert.Equal(1, entry.Count);
        Assert.Equal(2, entry.Quests.Count);
    }

    // The order the quests come in must not matter.
    [Fact]
    public void KeepList_CountsAKeyThatIsUsedAndThenHandedOverOnce()
    {
        var use = Objective("visit");
        use.RequiredKeys.Add(new List<Item> { MakeItem("key") });

        Assert.Equal(1, Assert.Single(Build(new[] { Quest("q1", use), Quest("q2", Objective("giveItem", 1, false, "key")) })).Count);
    }

    // Real quest: First in Line takes any 3 of 60 or so medical items.
    [Fact]
    public void KeepList_IncludesHandInsThatAcceptManyItems()
    {
        var keepList = Build(new[] { Quest("q", Objective("giveItem", 3, false, Enumerable.Range(0, 60).Select(i => $"med{i}").ToArray())) });

        Assert.Equal("Worth keeping, accepted for: 3x q", KeepList.Describe("med59", keepList));
    }

    [Fact]
    public void KeepList_Soon_LeavesOutLockedQuestsAndLaterHideoutLevels()
    {
        var locked = Quest("locked", Objective("giveItem", 1, false, "later"));
        locked.TaskRequirements.Add(new TaskStatusRequirement { Task = new TaskRef { Id = "active" } });
        var active = Quest("active", Objective("giveItem", 1, false, "now"));
        active.IsActive = true;

        var entries = Build(
            new[] { locked, active }, new[] { Station(0, ("next", 1, false), ("later", 1, false)) }, onlySoon: true);

        Assert.Equal(new[] { "next", "now" }, entries.Select(e => e.Name));
    }

    [Fact]
    public void Describe_SaysWhetherToKeepAnItem()
    {
        var keepList = Build(new[]
        {
            Quest("q1", Objective("giveItem", 3, true, "salewa")),
            Quest("q2", Objective("giveItem", 4, false, "salewa", "ifak")),
        });

        Assert.Equal("Keep 3 (3 must be found in raid); also accepted for: 4x q2", KeepList.Describe("salewa", keepList));
        Assert.Equal("Worth keeping, accepted for: 4x q2", KeepList.Describe("ifak", keepList));
        Assert.StartsWith("OK to sell", KeepList.Describe("junk", keepList));
    }

    [Fact]
    public void RaidPlan_ListsWhatToDoAndBringOnThatMap()
    {
        var mark = Objective("mark");
        mark.MarkerItem = MakeItem("MS2000");
        mark.Maps.Add(new GameMap { NormalizedName = "customs" });
        mark.RequiredKeys.Add(new List<Item> { MakeItem("key a"), MakeItem("key b") });
        var elsewhere = Objective("visit");
        elsewhere.Maps.Add(new GameMap { NormalizedName = "woods" });

        var here = Quest("here", mark, elsewhere, Objective("giveItem", 1, false, "handed in later"));
        var anywhere = Quest("anywhere", Objective("shoot", 5));
        var notStarted = Quest("not started", mark);
        here.IsActive = anywhere.IsActive = true;
        var quests = new[] { here, anywhere, notStarted };

        var plan = RaidPlanner.Build(quests, "customs");

        Assert.Equal(new[] { "mark" }, Assert.Single(plan.Quests).Objectives);
        Assert.Equal(new[] { "shoot (x5)" }, Assert.Single(plan.AnyMapQuests).Objectives);
        Assert.Equal(new[] { "key a or key b (here)" }, plan.Keys);
        Assert.Equal(new[] { "1x MS2000 (here)" }, plan.ItemsToBring);
        Assert.Equal(new Dictionary<string, int> { ["customs"] = 1, ["woods"] = 1 }, RaidPlanner.CountQuestsByMap(quests));
    }

    private static Ammo MakeAmmo(int penetration, params AmmoTraderOffer[] offers) => new()
    {
        Id = "a", Name = "a", ShortName = "a", Caliber = "c", Damage = 1, ArmorDamage = 1, PenetrationPower = penetration,
        FragmentationChance = 0, RicochetChance = 0, InitialSpeed = 1, Tracer = false, TraderOffers = offers.ToList(),
    };

    [Theory]
    [InlineData(5, "Aim for legs or unarmoured targets")]
    [InlineData(17, "Aim for legs; sometimes beats class 2 armour")]
    [InlineData(20, "Good against class 2 armour")]
    [InlineData(47, "Good against class 4 armour, sometimes class 5")]
    [InlineData(75, "Good against all armour")]
    public void Ammo_IsDescribedInPlainWords(int penetration, string expected) =>
        Assert.Equal(expected, AmmoGuide.Describe(MakeAmmo(penetration)));

    [Fact]
    public void Ammo_CanBuy_ChecksTraderLevelAndQuest()
    {
        var level2 = MakeAmmo(1, new AmmoTraderOffer { TraderName = "Prapor", LoyaltyLevel = 2, PriceRub = 1 });
        var behindQuest = MakeAmmo(1, new AmmoTraderOffer { TraderName = "Prapor", LoyaltyLevel = 1, PriceRub = 1, RequiredQuestName = "q" });
        var none = new HashSet<string>();

        Assert.False(AmmoGuide.CanBuy(level2, 1, none));
        Assert.True(AmmoGuide.CanBuy(level2, 2, none));
        Assert.False(AmmoGuide.CanBuy(behindQuest, 4, none));
        Assert.True(AmmoGuide.CanBuy(behindQuest, 1, new HashSet<string> { "q" }));
        Assert.False(AmmoGuide.CanBuy(MakeAmmo(1), 4, none));
    }

    [Fact]
    public void Character_IsSeparatePerMode_AndForgottenOnANewSeason()
    {
        var repo = new PlayerCharacterRepository(_tempDir);
        repo.Save(new PlayerCharacter { Level = 20, Faction = "BEAR", TraderLevel = 3 }, GameMode.PvpSeason);
        repo.Save(new PlayerCharacter { Level = 5 }, GameMode.Pve);

        Assert.False(repo.StartNewCharacter(GameMode.PvpSeason, DateTime.Now.AddHours(-1)));
        Assert.Equal(20, repo.Load(GameMode.PvpSeason).Level);

        Assert.True(repo.StartNewCharacter(GameMode.PvpSeason, DateTime.Now.AddHours(1)));
        Assert.Null(repo.Load(GameMode.PvpSeason).Level);
        Assert.Equal(1, repo.Load(GameMode.PvpSeason).TraderLevel);
        Assert.Equal(5, repo.Load(GameMode.Pve).Level);
    }

    // Field shapes copied from real json.tarkov.dev responses.
    [Fact]
    public void ParseTasks_ReadsKeysMapsMarkersAndRequirements()
    {
        var root = JsonSerializer.Deserialize<JsonElement>("""
            {"data": {"tasks": {"t1": {
              "id": "t1", "trader": "prapor", "factionName": "USEC",
              "traderRequirements": [
                {"requirementType": "level", "compareMethod": ">=", "value": 3, "trader": "prapor"}],
              "otherRequirements": [{"type": "dialogue", "traders": ["prapor"]}],
              "objectives": [{
                "id": "o1", "type": "mark", "maps": ["day", "night"], "markerItem": "ms2000", "requiredKeys": [["k1", "k2"]]}]
            }, "t2": {
              "id": "t2", "otherRequirements": [{"type": "globalVariable", "compareMethod": ">=", "value": 5}]
            }}}}
            """);

        var tasks = JsonTarkovDevClient.ParseTasks(
            root,
            new Dictionary<string, string>(),
            new Dictionary<string, string> { ["prapor"] = "Prapor" },
            new Dictionary<string, string> { ["ms2000"] = "MS2000 Marker", ["k1"] = "Key 1" },
            new Dictionary<string, string> { ["day"] = "factory", ["night"] = "factory" });

        var task = tasks[0];
        var objective = Assert.Single(task.Objectives);
        Assert.Equal("USEC", task.FactionName);
        Assert.Equal(("Prapor", 3), (task.TraderRequirements.Single().TraderName, task.TraderRequirements.Single().Level));
        Assert.False(task.HasHiddenRequirement);
        Assert.True(tasks[1].HasHiddenRequirement);
        Assert.Equal("factory", Assert.Single(objective.Maps).NormalizedName);
        Assert.Equal("MS2000 Marker", objective.MarkerItem!.Name);
        Assert.Equal(new[] { "Key 1", "k2" }, Assert.Single(objective.RequiredKeys).Select(k => k.Name));
    }

    [Fact]
    public void ParseExtracts_ReadsWhatItCostsToLeave()
    {
        var root = JsonSerializer.Deserialize<JsonElement>("""
            {"data": {"maps": {"m": {"normalizedName": "customs", "extracts": [
              {"id": "1", "name": "car", "faction": "pmc", "position": {"x": 1, "z": 2}, "transferItem": {"item": "5449016a4bdc2d6f028b456f", "count": 20000}},
              {"id": "2", "name": "boat", "faction": "pmc", "position": {"x": 1, "z": 2}, "transferItem": {"item": "note", "count": 1}},
              {"id": "3", "name": "gate", "faction": "pmc", "position": {"x": 1, "z": 2}}]}}}}
            """);

        var extracts = JsonTarkovDevClient.ParseExtracts(
            root, new Dictionary<string, string>(), new Dictionary<string, string> { ["note"] = "Note" })["customs"];

        Assert.Equal(
            new[] { ("car", true, null), ("boat", false, "Note"), ("gate", false, (string?)null) },
            extracts.Select(e => (e.Name, e.IsPaid, e.RequiredItemName)));
    }
}
