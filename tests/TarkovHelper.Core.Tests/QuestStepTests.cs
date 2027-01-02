using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Logs;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.Tests;

// Tracking which steps of a quest are done: recognising them on the game's
// quest screen, remembering them, and leaving them out of what's still to do.
public class QuestStepTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 28, 15, 0, 0);

    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "TarkovHelperQuestStepTests_" + Guid.NewGuid());

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private static QuestTask Quest(string name, params string[] steps) => new()
    {
        Id = name,
        Name = name,
        Objectives = steps.Select((s, i) => new TaskObjective { Id = $"{name}/{i}", Type = "visit", Description = s }).ToList(),
    };

    private static readonly QuestTask Pathfinder = Quest("Pathfinder",
        "Visit the Railway Exfil exit on Interchange",
        "Visit the Emercom Checkpoint exit on Interchange",
        "Visit the Power Station V-Ex exit on Interchange");

    private static readonly QuestTask Chemical = Quest("Chemical - Part 1",
        "Locate and obtain any information about the deputy chief’s past life on Customs",
        "Locate the sleeping place of the former deputy chief of security on Customs",
        "Locate and obtain any item that could help with the investigation",
        "Hand over the information",
        "Hand over the item");

    private static Dictionary<string, bool> StepsOf(QuestScreenMatch? match) =>
        Assert.IsType<QuestScreenMatch>(match).Steps.ToDictionary(s => s.Objective.Description, s => s.IsComplete);

    // Text exactly as read from a real screen, icons misread as letters and all.
    [Fact]
    public void Match_ReadsRealScreen()
    {
        var match = QuestScreenMatcher.Match(
            new[] { Pathfinder, Chemical, Quest("Golden Swag", "Hand over the information") },
            new QuestScreenRow[]
            {
                new("& Locate and obtain any information about the deputy chief's past life on Customs", true),
                new("52) (Optional) Locate the sleeping place of the former deputy chief of security on Customs", true),
                new("@ Hand over the information", true),
                new("&@ Locate and obtain any item that could help with the investigation", false),
            },
            new[] { "Golden Swag", "Customs", "activel", "SW", "Chemical - Part 1", "\"yw", "Objective(s)" });

        Assert.Same(Chemical, match!.Task);
        Assert.Equal(0, match.UnreadRows);
        Assert.Equal(
            new Dictionary<string, bool>
            {
                [Chemical.Objectives[0].Description] = true,
                [Chemical.Objectives[1].Description] = true,
                [Chemical.Objectives[3].Description] = true,
                [Chemical.Objectives[2].Description] = false,
            },
            StepsOf(match));
    }

    [Fact]
    public void Match_IgnoresCounterAndIcon()
    {
        var quest = Quest("Debut", "Hand over the item");

        var match = QuestScreenMatcher.Match(new[] { quest }, new[] { new QuestScreenRow("PP Hand over the item 3/5", false) }, new[] { "Debut" });

        Assert.Equal(0, match!.UnreadRows);
        Assert.False(StepsOf(match)["Hand over the item"]);
    }

    [Fact]
    public void Match_SharedStep_GoesByTheNameClosestToTheSteps()
    {
        var above = Quest("Golden Swag", "Hand over the information");
        var open = Quest("Bad Rep Evidence", "Hand over the information");

        var match = QuestScreenMatcher.Match(
            new[] { open, above }, new[] { new QuestScreenRow("Hand over the information", true) }, new[] { "Golden Swag", "Bad Rep Evidence" });

        Assert.Same(open, match!.Task);
    }

    // Daily tasks aren't in the data but are worded like real quests' steps.
    [Fact]
    public void Match_NameNotOnScreen_NeedsAnActiveQuestAndSeveralSteps()
    {
        var quest = Quest("Pathfinder", Pathfinder.Objectives.Select(o => o.Description).ToArray());
        var rows = quest.Objectives.Select(o => new QuestScreenRow(o.Description, true)).ToList();
        var story = new[] { "Some people say a pathfinder is what we need around here, so go and check them all out" };

        Assert.Null(QuestScreenMatcher.Match(new[] { quest }, rows, story));

        quest.IsActive = true;
        Assert.Null(QuestScreenMatcher.Match(new[] { quest }, rows.Take(1).ToList(), story));
        Assert.Equal(3, QuestScreenMatcher.Match(new[] { quest }, rows, story)!.Steps.Count);
    }

    [Fact]
    public void Match_TwoQuestsFitEquallyWell_RefusesUnlessOneIsActive()
    {
        var bear = Quest("Battery Change", "Hand over the item");
        var usec = Quest("Battery Change", "Hand over the item");
        var rows = new[] { new QuestScreenRow("Hand over the item", true) };

        Assert.Null(QuestScreenMatcher.Match(new[] { bear, usec }, rows, new[] { "Battery Change" }));

        usec.IsActive = true;
        Assert.Same(usec, QuestScreenMatcher.Match(new[] { bear, usec }, rows, new[] { "Battery Change" })!.Task);
    }

    // The game lists steps in its own order, so identical ones can't be told
    // apart - but if they're all done, it doesn't matter.
    [Fact]
    public void Match_StepsWithTheSameWording_OnlyReadWhenAllInTheSameState()
    {
        var quest = Quest("Stash", "Stash the item", "Stash the item");

        QuestScreenMatch Match(params bool[] states) => QuestScreenMatcher.Match(
            new[] { quest }, states.Select(s => new QuestScreenRow("Stash the item", s)).ToList(), new[] { "Stash" })!;

        Assert.Equal(new[] { true, true }, Match(true, true).Steps.Select(s => s.IsComplete));
        Assert.Empty(Match(true, false).Steps);
        Assert.Equal(2, Match(true, false).UnreadRows);
        Assert.Empty(Match(true).Steps);
    }

    [Fact]
    public void Match_UnclearRow_IsReportedNotGuessed()
    {
        var match = QuestScreenMatcher.Match(
            new[] { Pathfinder },
            new QuestScreenRow[]
            {
                new(Pathfinder.Objectives[0].Description, null), // colour and tick disagree
                new(Pathfinder.Objectives[1].Description, true),
                new("vv ~~ ee", true),
            },
            new[] { "Pathfinder" });

        Assert.Equal(2, match!.UnreadRows);
        Assert.Equal(Pathfinder.Objectives[1].Description, Assert.Single(match.Steps).Objective.Description);
    }

    // One misread character must not turn one step into its neighbour.
    [Fact]
    public void Match_StepsDifferingByOneCharacter()
    {
        var quest = Quest("Shaking Up", "Locate the hidden stash number 1", "Locate the hidden stash number 2");

        var clear = QuestScreenMatcher.Match(
            new[] { quest }, new[] { new QuestScreenRow("Locate the hidden stash number 2", true) }, new[] { "Shaking Up" });
        var misread = QuestScreenMatcher.Match(
            new[] { quest }, new[] { new QuestScreenRow("Locate the hidden stash number l", true) }, new[] { "Shaking Up" });

        Assert.Equal("Shaking Up/1", Assert.Single(clear!.Steps).Objective.Id);
        Assert.Empty(misread!.Steps);
        Assert.Equal(1, misread.UnreadRows);
    }

    private QuestRepository MakeRepository()
    {
        Directory.CreateDirectory(_tempDir);
        const string tasks = """
            { "SchemaVersion":11, "Tasks": [ { "Id": "q", "Name": "q", "Objectives": [ { "Id": "a" }, { "Id": "b" } ] } ] }
            """;
        File.WriteAllText(Path.Combine(_tempDir, "tasks-cache.json"), tasks);
        File.WriteAllText(Path.Combine(_tempDir, "tasks-cache-pve.json"), tasks);
        File.WriteAllText(Path.Combine(_tempDir, "tasks-cache-season.json"), tasks);
        return new QuestRepository(new JsonTarkovDevClient(), _tempDir);
    }

    private static async Task<string> DoneSteps(QuestRepository repository, GameMode mode) =>
        string.Join(',', (await repository.LoadTasksAsync(mode)).Single(t => t.Id == "q").Objectives.Where(o => o.IsComplete).Select(o => o.Id));

    [Fact]
    public async Task Steps_AreRememberedPerCharacterAndCanBeUnticked()
    {
        var repository = MakeRepository();

        repository.SetObjectivesComplete("q", new[] { ("a", true), ("b", true) }, GameMode.PvpSeason);
        repository.SetObjectivesComplete("q", new[] { ("b", false) }, GameMode.PvpSeason);

        Assert.Equal("a", await DoneSteps(MakeRepository(), GameMode.PvpSeason));
        Assert.Equal("", await DoneSteps(repository, GameMode.Regular));
        Assert.Equal("", await DoneSteps(repository, GameMode.Pve));
    }

    [Fact]
    public async Task Steps_AreClearedForANewCharacterWithABackup()
    {
        var repository = MakeRepository();
        repository.SetObjectivesComplete("q", new[] { ("a", true) }, GameMode.PvpSeason);
        repository.SetObjectivesComplete("q", new[] { ("b", true) }, GameMode.Pve);

        repository.StartNewCharacter(GameMode.PvpSeason, Now);

        Assert.Equal("", await DoneSteps(repository, GameMode.PvpSeason));
        Assert.Equal("b", await DoneSteps(repository, GameMode.Pve));
        Assert.Single(Directory.GetFiles(_tempDir, "quest-steps-season.before-*.json"));
    }

    [Fact]
    public async Task Steps_AreClearedWhenAQuestIsAcceptedAgain()
    {
        var repository = MakeRepository();
        repository.SetObjectivesComplete("q", new[] { ("a", true) }, GameMode.Regular);

        repository.SetTaskActive("q", true, GameMode.Regular);

        Assert.Equal("", await DoneSteps(repository, GameMode.Regular));
    }

    // EFT's old logs are replayed on every launch.
    [Fact]
    public async Task Steps_SurviveHistoryBeingReplayed()
    {
        var repository = MakeRepository();
        var redone = new[] { ("q", QuestTaskStatus.Started), ("q", QuestTaskStatus.Finished), ("q", QuestTaskStatus.Started) };

        // Finished last time the app was open, accepted again since.
        repository.SetTaskComplete("q", true, GameMode.Regular);
        repository.SetObjectivesComplete("q", new[] { ("a", true) }, GameMode.Regular);
        repository.ApplyStatusHistory(redone, GameMode.Regular);
        Assert.Equal("", await DoneSteps(repository, GameMode.Regular));

        repository.SetObjectivesComplete("q", new[] { ("b", true) }, GameMode.Regular);
        repository.ApplyStatusHistory(redone, GameMode.Regular);
        Assert.Equal("b", await DoneSteps(repository, GameMode.Regular));
    }

    [Fact]
    public void FinishedSteps_LeaveMapAndRaidPlan()
    {
        var quest = Quest("q", "on customs", "on woods");
        quest.IsActive = true;
        quest.Objectives[0].Zones.Add(new ObjectiveZone { MapNormalizedName = "customs" });
        quest.Objectives[0].RequiredKeys.Add(new List<Item> { new() { Id = "key", Name = "key" } });
        quest.Objectives[1].Zones.Add(new ObjectiveZone { MapNormalizedName = "woods" });
        Assert.Single(ObjectiveMarkerFactory.BuildForMap(new[] { quest }, "customs"));
        Assert.Single(RaidPlanner.Build(new[] { quest }, "customs").Keys);

        quest.Objectives[0].IsComplete = true;

        Assert.Empty(ObjectiveMarkerFactory.BuildForMap(new[] { quest }, "customs"));
        Assert.Single(ObjectiveMarkerFactory.BuildForMap(new[] { quest }, "woods"));
        Assert.Empty(RaidPlanner.Build(new[] { quest }, "customs").Quests);
        Assert.Empty(RaidPlanner.Build(new[] { quest }, "customs").Keys);
        Assert.Equal(new[] { "woods" }, RaidPlanner.CountQuestsByMap(new[] { quest }).Keys);
    }

    [Theory]
    [InlineData(false, false, 3)]
    [InlineData(true, false, 3)] // found, but still to be handed over
    [InlineData(true, true, 0)]
    [InlineData(false, true, 0)] // handed over, so finding them is moot
    public void FinishedSteps_FreeUpItems(bool found, bool handedOver, int expected)
    {
        TaskObjective Step(string type, bool done) => new()
        {
            Id = type, Type = type, Count = 3, FoundInRaid = true, IsComplete = done, Items = { new Item { Id = "salewa", Name = "salewa" } },
        };
        var quest = new QuestTask { Id = "q", Name = "q", Objectives = { Step("findItem", found), Step("giveItem", handedOver) } };

        var keep = KeepList.Build(new[] { quest }, Array.Empty<HideoutStation>(), new PlayerCharacter(), onlySoon: false);

        Assert.Equal(expected, keep.Sum(e => e.Count));
        Assert.Equal(expected, keep.Sum(e => e.FoundInRaidCount));
    }
}
