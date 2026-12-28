using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.Tests;

// Working out which quest steps are done from the game's pop-ups.
public class QuestPopupTests
{
    private static readonly DateTime Now = new(2026, 12, 28, 17, 38, 0);

    private readonly QuestPopupTracker _tracker = new();

    private static TaskObjective Step(string id, string type = "visit", string? map = "customs", bool done = false) => new()
    {
        Id = id, Type = type, Description = id, IsComplete = done,
        Maps = map is null ? new() : new() { new GameMap { NormalizedName = map } },
    };

    private static QuestTask Quest(string name, params TaskObjective[] steps) =>
        new() { Id = name, Name = name, IsActive = true, Objectives = steps.ToList(), Trader = new Trader { Name = "Prapor" } };

    private string Finished(QuestTask quest, bool isInRaid = true, string? map = "customs")
    {
        var finished = _tracker.FindFinishedSteps(quest, isInRaid, map);
        finished.ForEach(o => o.IsComplete = true);
        return string.Join(',', finished.Select(o => o.Id));
    }

    // Text as read from real screenshots.
    [Theory]
    [InlineData("Task Tigr Safari is ready to be completed", "Tigr Safari", true)]
    [InlineData("Task Tigr Safariisreadytobecompleted =~", "Tigr Safari", true)]
    [InlineData("Subtask completed: Big Sale", "Big Sale", false)]
    [InlineData("Subtask completed: Blg Sale", "Big Sale", false)]
    public void FindNew_ReadsBothKinds(string line, string quest, bool isWholeQuest)
    {
        var tasks = new[] { Quest("Tigr Safari"), Quest("Big Sale"), Quest("Search Mission") };

        var popup = Assert.Single(_tracker.FindNew(new[] { line }, tasks, Now));

        Assert.Equal(quest, popup.Task.Name);
        Assert.Equal(isWholeQuest, popup.IsWholeQuest);
    }

    [Fact]
    public void FindNew_IgnoresOtherTextUnknownQuestsAndUnclearNames()
    {
        var notStarted = Quest("Search Mission");
        notStarted.IsActive = false;
        var tasks = new[] { Quest("Chemical - Part 1"), Quest("Chemical - Part 2"), notStarted };

        Assert.Empty(_tracker.FindNew(new[]
        {
            "Insurance has been returned",
            "Subtask completed: Elimination", // a daily task
            "Subtask completed: Search Mission",
            "Subtask completed: Chemical - Part l",
        }, tasks, Now));
        Assert.Equal("Chemical - Part 2", Assert.Single(
            _tracker.FindNew(new[] { "Subtask completed: Chemical - Part 2" }, tasks, Now)).Task.Name);
    }

    [Fact]
    public void FindNew_CountsEachPopupOnceWhileItsShowing()
    {
        var tasks = new[] { Quest("Big Sale") };
        const string line = "Subtask completed: Big Sale";
        int At(int second, params string[] lines) => _tracker.FindNew(lines, tasks, Now.AddSeconds(second)).Count;

        Assert.Equal(1, At(0, line));
        Assert.Equal(0, At(1, line));
        Assert.Equal(0, At(2)); // misread once
        Assert.Equal(0, At(3, line));
        Assert.Equal(1, At(4, line, line)); // a second one joins it
        Assert.Equal(0, At(5, line));
        Assert.Equal(1, At(60, line));
    }

    [Fact]
    public void OnlyStepItCouldBe_IsFinished()
    {
        var quest = Quest("q", Step("a", done: true), Step("b"), Step("woods", map: "woods"), Step("hand over", "giveItem", map: null));

        Assert.Equal("b", Finished(quest));
    }

    [Fact]
    public void SeveralItCouldBe_NothingUntilAllMustBeDone()
    {
        var quest = Quest("q", Step("a"), Step("b"), Step("any map", "shoot", map: null), Step("woods", map: "woods"));

        Assert.Equal("", Finished(quest));
        Assert.Equal("", Finished(quest));
        Assert.Equal("a,b,any map", Finished(quest));
        Assert.Equal("woods", Finished(quest, map: "woods"));
    }

    // An item can be dropped and picked up again, giving two pop-ups for one step.
    [Fact]
    public void RepeatedPopups_ProveNothingAboutItems()
    {
        var quest = Quest("q", Step("a"), Step("find", "findQuestItem"));

        Assert.Equal("", Finished(quest));
        Assert.Equal("", Finished(quest));
        Assert.Equal("", Finished(quest));

        quest.Objectives[0].IsComplete = true;
        _tracker.Forget("q");
        Assert.Equal("find", Finished(quest));
        Assert.True(QuestPopupTracker.IsLostOnDeath(quest.Objectives[1]));
    }

    [Fact]
    public void OutsideARaid_AnyStepCountsAsPossible()
    {
        var quest = Quest("q", Step("a"), Step("hand over", "giveItem", map: null));

        Assert.Equal("", Finished(quest, isInRaid: false));

        quest.Objectives[0].IsComplete = true;
        _tracker.ForgetAll();
        Assert.Equal("hand over", Finished(quest, isInRaid: false));
    }

    // They're met in raids, so a hand-in there can't be ruled out.
    [Fact]
    public void TraderMetInRaid_HandInsStayPossible()
    {
        var quest = Quest("q", Step("a"), Step("hand over", "giveItem", map: null));
        quest.Trader.Name = "Lightkeeper";

        Assert.Equal("", Finished(quest));
    }

    [Fact]
    public void MapNotKnown_NoStepIsRuledOutByMap()
    {
        Assert.Equal("", Finished(Quest("q", Step("a"), Step("woods", map: "woods")), map: null));
    }
}
