using TarkovHelper.Core;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.Tests;

public class UntarSeasonTests
{
    private const string LayTheCable = "6b13ebdbf644adbfe16e57c1";
    private const string RollCall = "6b1404c38be245a9ae414428";

    private static List<QuestTask> Quests()
    {
        var quests = new List<QuestTask>();
        UntarSeason.AddQuestsTo(quests);
        return quests;
    }

    [Theory]
    [InlineData(GameMode.PvpSeason, "2027-01-02", true)]
    [InlineData(GameMode.PvpSeason, "2027-07-01", false)]
    [InlineData(GameMode.Regular, "2027-01-02", false)]
    [InlineData(GameMode.Pve, "2027-01-02", false)]
    public void IsOn_OnlyForTheSeasonItself(GameMode mode, string date, bool expected)
    {
        Assert.Equal(expected, UntarSeason.IsOn(mode, DateTime.Parse(date, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Quests_HaveUniqueIdsAndFollowOnesThatExist()
    {
        var quests = Quests();

        Assert.Equal(quests.Count, quests.Select(q => q.Id).Distinct().Count());
        Assert.Equal(quests.Sum(q => q.Objectives.Count), quests.SelectMany(q => q.Objectives).Select(o => o.Id).Distinct().Count());
        Assert.All(quests.SelectMany(q => q.TaskRequirements), r => Assert.Contains(quests, q => q.Id == r.Task.Id));
    }

    [Fact]
    public void Quests_TarkovDevHas_AreLeftAlone()
    {
        var quests = new List<QuestTask> { new() { Id = LayTheCable, Name = "From tarkov.dev" } };

        UntarSeason.AddQuestsTo(quests);

        Assert.Equal("From tarkov.dev", quests.Single(q => q.Id == LayTheCable).Name);
    }

    [Fact]
    public void QuestsWithoutSteps_AreOnlyShownOnceThePlayerHasThem()
    {
        var quests = Quests();
        quests.Single(q => q.Id == RollCall).IsActive = true;

        UntarSeason.RemoveUnhelpfulQuests(quests);

        Assert.Equal(RollCall, Assert.Single(quests, q => q.Objectives.Count == 0).Id);
        Assert.Contains(quests, q => q.Id == LayTheCable);
    }

    [Fact]
    public void LayTheCable_IsInThePlanForBothItsMaps()
    {
        var quests = Quests();
        quests.Single(q => q.Id == LayTheCable).IsActive = true;

        Assert.Equal(2, Assert.Single(RaidPlanner.Build(quests, "customs").Quests).Objectives.Count);
        Assert.Equal(2, Assert.Single(RaidPlanner.Build(quests, "interchange").Quests).Objectives.Count);
        Assert.StartsWith("2x AA Battery or ", Assert.Single(RaidPlanner.Build(quests, "customs").ItemsToBring).Name);
        Assert.Equal(2, ObjectiveMarkerFactory.BuildForMap(quests, "customs").Count);
    }

    // The game writes the name with what's in brackets.
    [Fact]
    public void QuestIsRecognisedByTheNameInTheGame()
    {
        var quests = Quests();
        quests.Single(q => q.Id == LayTheCable).IsActive = true;

        var popup = new QuestPopupTracker().FindNew(
            new[] { "Task [UNTAR Control] Lay the Cable is ready to be completed" }, quests, DateTime.UtcNow);

        Assert.Equal(LayTheCable, Assert.Single(popup).Task.Id);
    }

    [Fact]
    public void Extracts_GetTheSeasonsRules()
    {
        MapExtract Extract(string name, string faction) => new() { Name = name, Faction = faction };
        var customs = new List<MapExtract>
        {
            Extract("Trailer Park", "pmc"), Extract("Trailer Park", "scav"), Extract("ZB-1011", "pmc"),
            Extract("Boiler Room Basement (Co-op)", "shared"), Extract("UN Checkpoint", "pmc"),
        };
        var groundZero = new List<MapExtract> { Extract("Nakatani Basement Stairs", "shared"), Extract("Pinewood Basement (Co-Op)", "shared") };

        UntarSeason.ApplyTo(new() { ["customs"] = customs, ["ground-zero-21"] = groundZero });

        Assert.Equal(
            new[] { "Needs a GPS navigator", null, "Opens later in the raid. Players say: about 10 minutes in", null },
            customs.Select(e => e.Rule));
        Assert.Equal("For PMCs: needs Endurance 5", Assert.Single(groundZero).Rule);
    }
}
