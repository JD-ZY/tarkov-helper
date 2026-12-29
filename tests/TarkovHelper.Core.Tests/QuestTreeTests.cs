using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.Tests;

public class QuestTreeTests
{
    private static QuestTask Quest(string id, params string[] after) => new()
    {
        Id = id,
        Name = id,
        TaskRequirements = after.Select(a => new TaskStatusRequirement { Task = new TaskRef { Id = a }, Status = new() { "complete" } }).ToList(),
    };

    private static (int Column, double Row) PlaceOf(QuestTree tree, string id)
    {
        var node = tree.Nodes.Single(n => n.Quest.Id == id);
        return (node.Column, node.Row);
    }

    [Fact]
    public void Build_PutsAQuestAfterEverythingItNeeds_AndHalfwayBetweenWhatItLeadsTo()
    {
        var tree = QuestTree.Build(new[] { Quest("a"), Quest("b", "a"), Quest("c", "a"), Quest("d", "b") });

        Assert.Equal((0, 0.5), PlaceOf(tree, "a"));
        Assert.Equal((1, 0), PlaceOf(tree, "b"));
        Assert.Equal((1, 1), PlaceOf(tree, "c"));
        Assert.Equal((2, 0), PlaceOf(tree, "d"));
    }

    [Fact]
    public void Build_LeavesOutLinksThatOtherLinksAlreadySay()
    {
        var tree = QuestTree.Build(new[] { Quest("a"), Quest("b", "a"), Quest("c", "a", "b") });

        Assert.Equal(new[] { "a>b", "b>c" }, tree.Links.Select(l => $"{l.From.Quest.Id}>{l.To.Quest.Id}").Order());
        Assert.Equal(2, PlaceOf(tree, "c").Column);
    }

    [Fact]
    public void Build_PutsQuestsOnTheirOwnBelow_AndIgnoresOnesThatArentShown()
    {
        var tree = QuestTree.Build(new[] { Quest("a"), Quest("b", "a"), Quest("x", "elsewhere"), Quest("y") });

        Assert.Equal((0, 1), PlaceOf(tree, "x"));
        Assert.Equal((1, 1), PlaceOf(tree, "y"));
        Assert.Single(tree.Links);
    }

    [Fact]
    public void Build_SurvivesQuestsThatNeedEachOther()
    {
        var tree = QuestTree.Build(new[] { Quest("a", "b"), Quest("b", "a"), Quest("c", "c") });

        Assert.Equal(3, tree.Nodes.Count);
    }

    [Fact]
    public void Build_Nothing_IsEmpty() => Assert.Equal((0, 0d), (QuestTree.Build(Array.Empty<QuestTask>()).Columns, QuestTree.Build(Array.Empty<QuestTask>()).Rows));
}
