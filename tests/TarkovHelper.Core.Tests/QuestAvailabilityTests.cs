using TarkovHelper.Core;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.Tests;

public class QuestAvailabilityTests
{
    private static QuestTask MakeTask(string id, bool isComplete, params string[] prerequisiteIds)
    {
        return new QuestTask
        {
            Id = id,
            Name = id,
            Trader = new Trader { Name = "Prapor" },
            IsComplete = isComplete,
            TaskRequirements = prerequisiteIds
                .Select(p => new TaskStatusRequirement { Task = new TaskRef { Id = p }, Status = new List<string> { "complete" } })
                .ToList(),
        };
    }

    private static bool CanStart(QuestTask task, PlayerCharacter character, params QuestTask[] others) =>
        QuestAvailability.CanStart(task, QuestAvailability.IndexById(others.Append(task)), character);

    [Theory]
    [InlineData(null, true)]
    [InlineData(9, false)]
    [InlineData(10, true)]
    public void CanStart_ChecksLevelOnlyIfEntered(int? level, bool expected)
    {
        var task = MakeTask("t1", isComplete: false);
        task.MinPlayerLevel = 10;

        Assert.Equal(expected, CanStart(task, new PlayerCharacter { Level = level }));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("BEAR", true)]
    [InlineData("USEC", false)]
    public void CanStart_LeavesOutTheOtherFactionsQuests(string? faction, bool expected)
    {
        var task = MakeTask("t1", isComplete: false);
        task.FactionName = "BEAR";

        Assert.Equal(expected, CanStart(task, new PlayerCharacter { Faction = faction }));
    }

    [Fact]
    public void QuestsBefore_GoesAllTheWayBack_WithoutTheOnesAlreadyDone()
    {
        var done = MakeTask("done", isComplete: true);
        var first = MakeTask("first", isComplete: false, "done");
        var left = MakeTask("left", isComplete: false, "first");
        var right = MakeTask("right", isComplete: false, "first", "not-in-the-data");
        var last = MakeTask("last", isComplete: false, "left", "right");

        // Going round in a circle mustn't hang.
        first.TaskRequirements.Add(new TaskStatusRequirement { Task = new TaskRef { Id = "last" }, Status = new List<string> { "complete" } });

        var before = QuestAvailability.QuestsBefore(last, QuestAvailability.IndexById(new[] { done, first, left, right, last }));

        Assert.Equal(new[] { "first", "left", "right" }, before.Select(t => t.Id).Order());
    }

    [Fact]
    public void CanStart_ChecksTraderLevel()
    {
        var task = MakeTask("t1", isComplete: false);
        task.TraderRequirements.Add(new TaskTraderRequirement { TraderName = "Prapor", Level = 2 });

        Assert.False(CanStart(task, new PlayerCharacter()));
        Assert.True(CanStart(task, new PlayerCharacter { TraderLevel = 2 }));
    }

    // Real data: over 150 quests list only a hidden counter, which made a
    // new character look able to start 200 quests.
    [Fact]
    public void CanStart_LeavesOutQuestsWithHiddenRequirements()
    {
        var task = MakeTask("t1", isComplete: false);
        task.HasHiddenRequirement = true;

        Assert.False(CanStart(task, new PlayerCharacter()));
    }

    [Fact]
    public void CanStart_LeavesOutQuestsAlreadyStarted()
    {
        var task = MakeTask("t1", isComplete: false);
        task.IsActive = true;

        Assert.False(CanStart(task, new PlayerCharacter()));
    }

    [Fact]
    public void PrerequisiteThatOnlyHasToBeStarted_IsMetByAnActiveQuest()
    {
        var first = MakeTask("t1", isComplete: false);
        first.IsActive = true;
        var needsStarted = MakeTask("t2", isComplete: false, "t1");
        needsStarted.TaskRequirements[0].Status = new List<string> { "active" };
        var needsFinished = MakeTask("t3", isComplete: false, "t1");

        Assert.True(CanStart(needsStarted, new PlayerCharacter(), first));
        Assert.False(CanStart(needsFinished, new PlayerCharacter(), first));
    }

    [Fact]
    public void TaskWithNoPrerequisites_IsAvailable()
    {
        var task = MakeTask("t1", isComplete: false);
        var index = QuestAvailability.IndexById(new[] { task });

        Assert.True(QuestAvailability.IsAvailable(task, index));
    }

    [Fact]
    public void CompletedTask_IsNeverAvailable()
    {
        var task = MakeTask("t1", isComplete: true);
        var index = QuestAvailability.IndexById(new[] { task });

        Assert.False(QuestAvailability.IsAvailable(task, index));
    }

    [Fact]
    public void TaskWithIncompletePrerequisite_IsNotAvailable()
    {
        var prereq = MakeTask("t1", isComplete: false);
        var dependent = MakeTask("t2", isComplete: false, "t1");
        var index = QuestAvailability.IndexById(new[] { prereq, dependent });

        Assert.False(QuestAvailability.IsAvailable(dependent, index));
    }

    [Fact]
    public void TaskWithCompletedPrerequisite_BecomesAvailable()
    {
        var prereq = MakeTask("t1", isComplete: true);
        var dependent = MakeTask("t2", isComplete: false, "t1");
        var index = QuestAvailability.IndexById(new[] { prereq, dependent });

        Assert.True(QuestAvailability.IsAvailable(dependent, index));
    }

    [Fact]
    public void TaskWithMultiplePrerequisites_RequiresAllComplete()
    {
        var prereq1 = MakeTask("t1", isComplete: true);
        var prereq2 = MakeTask("t2", isComplete: false);
        var dependent = MakeTask("t3", isComplete: false, "t1", "t2");
        var index = QuestAvailability.IndexById(new[] { prereq1, prereq2, dependent });

        Assert.False(QuestAvailability.IsAvailable(dependent, index));
    }

    [Fact]
    public void UnknownPrerequisiteId_TreatedAsIncomplete()
    {
        // Defends against a prerequisite task missing from the fetched set
        // (e.g. a faction-specific task on the other faction's tree).
        var dependent = MakeTask("t2", isComplete: false, "missing-task-id");
        var index = QuestAvailability.IndexById(new[] { dependent });

        Assert.False(QuestAvailability.IsAvailable(dependent, index));
    }
}
