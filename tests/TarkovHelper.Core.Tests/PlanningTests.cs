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

    // The player only ever gets one of the two.
    [Theory]
    [InlineData(null, 7)]
    [InlineData("USEC", 7)]
    [InlineData("BEAR", 5)]
    public void KeepList_QuestWithAVersionPerSide_CountsOnce(string? side, int expected)
    {
        var usec = Quest("usec", Objective("giveItem", 5, false, "rig"));
        var bear = Quest("bear", Objective("giveItem", 3, false, "rig"));
        var both = Quest("both", Objective("giveItem", 2, false, "rig"));
        (usec.FactionName, bear.FactionName, both.FactionName) = ("USEC", "BEAR", "Any");

        var entry = Assert.Single(KeepList.Build(
            new[] { usec, bear, both }, Array.Empty<HideoutStation>(), new PlayerCharacter { Faction = side }, onlySoon: false));

        Assert.Equal(expected, entry.Count);
        Assert.Equal(side is null ? 3 : 2, entry.Quests.Count);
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
        Assert.Single(KeepList.UsesOf("salewa", keepList));
        Assert.Empty(KeepList.UsesOf("ifak", keepList));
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
        Assert.Equal(new[] { "key a or key b (here)" }, plan.Keys.Select(k => k.Label));
        Assert.Equal(new[] { "1x MS2000 (here)" }, plan.ItemsToBring.Select(i => i.Label));
        Assert.Equal(new Dictionary<string, int> { ["customs"] = 1, ["woods"] = 1 }, RaidPlanner.CountQuestsByMap(quests));
    }

    [Fact]
    public void RaidBriefing_SaysWhatMattersOnThatMap()
    {
        var mark = Objective("mark");
        mark.Description = "Mark the van on Factory with a marker";
        mark.MarkerItem = MakeItem("MS2000");
        mark.RequiredKeys.Add(new List<Item> { MakeItem("key a") });
        var visit = Objective("visit");
        mark.Maps.Add(new GameMap { NormalizedName = "factory" });
        visit.Maps.Add(new GameMap { NormalizedName = "factory" });
        var quest = Quest("here", mark, visit);
        quest.IsActive = true;
        var details = new MapDetails
        {
            Bosses =
            {
                new BossSpawn { Name = "Cultists", Chance = 0.02 },
                new BossSpawn { Name = "Tagilla", Chance = 0.2 },
                new BossSpawn { Name = "Raiders", Chance = 1, IsTriggered = true },
            },
        };

        var briefing = RaidBriefing.Build(new[] { quest }, "night-factory", details)!;

        Assert.Equal("Night Factory: 1 quest", briefing.Title);
        Assert.Equal("Bring: key a, 1x MS2000", briefing.ToBring);
        Assert.Equal(
            new[] { new BriefingLine("here", "Mark the van with a marker (+1 more)"), new BriefingLine("Bosses", "Tagilla 20%, Cultists 2%") },
            briefing.Lines);

        var goons = new GoonReport { Map = "factory", SeenAt = DateTime.UtcNow.AddMinutes(-20.5) };
        Assert.Equal(new BriefingLine("The Goons", "reported here 20 min ago"), RaidBriefing.Build(new[] { quest }, "night-factory", details, goons)!.Lines[^1]);
        Assert.Null(RaidBriefing.Build(new[] { quest }, "woods", null, goons));

        // The one a quest is about goes first.
        var kill = Objective("shoot");
        kill.TargetIds.Add("sectantWarrior");
        details.Bosses[0].MobIds.Add("sectantWarrior");
        var hunt = Quest("hunt", kill);
        hunt.IsActive = true;
        Assert.Equal("Cultists 2% (for a quest), Tagilla 20%", RaidBriefing.Build(new[] { hunt }, "factory", details)!.Lines[^1].Text);

        // Nothing to do there and no bosses.
        Assert.Null(RaidBriefing.Build(new[] { quest }, "woods", null));
    }

    [Fact]
    public void RaidBriefing_DuringARaid_HasTheNearestStepFirst()
    {
        TaskObjective Visit(string text, float z)
        {
            var step = Objective("visit");
            step.Description = text;
            step.Zones.Add(new ObjectiveZone { MapNormalizedName = "customs", Z = z });
            step.Maps.Add(new GameMap { NormalizedName = "customs" });
            return step;
        }

        var near = Visit("Visit the bus on Customs", 40);
        near.RequiredKeys.Add(new List<Item> { MakeItem("key a") });
        var quest = Quest("q", Visit("Visit the tower on Customs", 300), near);
        quest.IsActive = true;
        var player = new Core.Position.PlayerPosition(0, 1, 0, 0, default);

        var card = RaidBriefing.DuringRaid(new[] { quest }, "customs", player, new[] { "ZB-1011, 90 m" }, _ => false);

        Assert.Equal(
            new[]
            {
                new BriefingLine("q", "↑ 40 m, ahead: Visit the bus, needs key a"), new BriefingLine("q", "↑ 300 m, ahead: Visit the tower"),
                new BriefingLine("Extract", "ZB-1011, 90 m"),
            },
            card.Lines);
        Assert.DoesNotContain("needs", RaidBriefing.DuringRaid(new[] { quest }, "customs", player, Array.Empty<string>(), _ => true).Lines[0].Text);
    }

    [Fact]
    public void RaidBriefing_StaysShort()
    {
        var quests = Enumerable.Range(1, 12).Select(i =>
        {
            var visit = Objective("visit");
            visit.Maps.Add(new GameMap { NormalizedName = "customs" });
            visit.RequiredKeys.Add(new List<Item> { MakeItem($"key {i:00}") });
            var quest = Quest($"quest {i:00}", visit);
            quest.IsActive = true;
            return quest;
        });

        var briefing = RaidBriefing.Build(quests, "customs", null)!;

        Assert.Equal("Bring: key 01, key 02, key 03, key 04, key 05, key 06, key 07, key 08, key 09, key 10 and 2 more", briefing.ToBring);
        Assert.Equal(6, briefing.Lines.Count);
        Assert.Equal("Also", briefing.Lines[^1].Name);
    }

    [Fact]
    public void AmmoGoesThrough_ListsTheHardestHittingRoundOfEachCaliber()
    {
        static Ammo Round(string id, string caliber, int penetration, int damage, int level = 1) => new()
        {
            Id = id, Name = id, ShortName = id, Caliber = caliber, PenetrationPower = penetration, Damage = damage,
            ArmorDamage = 1, FragmentationChance = 0, RicochetChance = 0, InitialSpeed = 1, Tracer = false,
            TraderOffers = { new AmmoTraderOffer { TraderName = "Prapor", LoyaltyLevel = level, PriceRub = 1 } },
        };
        var ammo = new[] { Round("weak", "9", 20, 90), Round("a", "9", 42, 40), Round("b", "9", 40, 50), Round("c", "5", 45, 60), Round("late", "5", 45, 80, level: 3) };

        Assert.Equal(new[] { "c", "b" }, AmmoGuide.GoesThrough(ammo, 4, new PlayerCharacter(), new HashSet<string>()).Select(a => a.Id));
    }


    private static Ammo MakeAmmo(int penetration, params AmmoTraderOffer[] offers) => new()
    {
        Id = "a", Name = "a", ShortName = "a", Caliber = "c", Damage = 1, ArmorDamage = 1, PenetrationPower = penetration,
        FragmentationChance = 0, RicochetChance = 0, InitialSpeed = 1, Tracer = false, TraderOffers = offers.ToList(),
    };

    [Theory]
    [InlineData(34, 4, ArmorResult.Stopped)]
    [InlineData(35, 4, ArmorResult.Sometimes)]
    [InlineData(40, 4, ArmorResult.GoesThrough)]
    [InlineData(75, 6, ArmorResult.GoesThrough)]
    public void Ammo_IsRatedAgainstEachArmorClass(int penetration, int armorClass, ArmorResult expected) =>
        Assert.Equal(expected, AmmoGuide.Rate(penetration, armorClass));

    [Fact]
    public void Ammo_CanBuy_ChecksTraderLevelAndQuest()
    {
        var level2 = MakeAmmo(1, new AmmoTraderOffer { TraderName = "Prapor", LoyaltyLevel = 2, PriceRub = 1 });
        var behindQuest = MakeAmmo(1, new AmmoTraderOffer { TraderName = "Prapor", LoyaltyLevel = 1, PriceRub = 1, RequiredQuestName = "q" });
        var none = new HashSet<string>();

        Assert.False(AmmoGuide.CanBuy(level2, Level(1), none));
        Assert.True(AmmoGuide.CanBuy(level2, Level(2), none));
        Assert.False(AmmoGuide.CanBuy(behindQuest, Level(4), none));
        Assert.True(AmmoGuide.CanBuy(behindQuest, Level(1), new HashSet<string> { "q" }));
        Assert.False(AmmoGuide.CanBuy(MakeAmmo(1), Level(4), none));

        // A level set for the trader itself goes before the one for all of them.
        var trader = level2.TraderOffers[0].TraderName;
        Assert.False(AmmoGuide.CanBuy(level2, new PlayerCharacter { TraderLevel = 4, TraderLevels = { [trader] = 1 } }, none));

        static PlayerCharacter Level(int level) => new() { TraderLevel = level };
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
              {"id": "4", "name": "UN car", "faction": "pmc", "position": {"x": 1, "z": 2}, "transferItem": {"item": "569668774bdc2da2298b4568", "count": 150}},
              {"id": "3", "name": "gate", "faction": "pmc", "position": {"x": 1, "z": 2}}]}}}}
            """);

        var extracts = JsonTarkovDevClient.ParseExtracts(
            root, new Dictionary<string, string>(), new Dictionary<string, string> { ["note"] = "Note" })["customs"];

        Assert.Equal(
            new[] { ("car", "roubles", null), ("boat", null, "Note"), ("UN car", "euros", null), ("gate", (string?)null, (string?)null) },
            extracts.Select(e => (e.Name, e.PaidWith, e.RequiredItemName)));
    }
}
