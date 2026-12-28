using TarkovHelper.Core;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.Tests;

// The row texts are what came out of reading real screenshots.
public class RaidExtractListTests
{
    private static MapExtract Extract(string name, string faction = "pmc") => new() { Id = $"{name}/{faction}", Name = name, Faction = faction };

    private static ExtractListRow Row(string name, bool isUncertain = false, string? other = null) => new(name, IsScav: false, isUncertain, other);

    private static readonly List<MapExtract> Factory = new()
    {
        Extract("Med Tent Gate"), Extract("Cellars"), Extract("Gate 3", "scav"), Extract("Gate 3"), Extract("Smugglers' Passage"),
        Extract("Courtyard Gate"), Extract("Camera Bunker Door", "scav"), Extract("Gate 2"), Extract("Office Window", "scav"), Extract("Gate 0"),
    };

    private static readonly List<MapExtract> Woods = new()
    {
        Extract("ZB-016"), Extract("ZB-014"), Extract("UN Roadblock South", "scav"), Extract("UN Roadblock South"), Extract("UN Roadblock North"),
        Extract("RUAF Roadblock", "scav"), Extract("RUAF Gate"), Extract("Friendship Bridge (Co-Op)", "shared"), Extract("UN Bridge V-Ex"),
        Extract("Bridge V-Ex"), Extract("Outskirts"), Extract("Outskirts", "scav"), Extract("Power Line Passage (Flare)"), Extract("Boat", "scav"),
    };

    private static readonly List<MapExtract> Customs = new()
    {
        Extract("ZB-1011"), Extract("ZB-1011", "scav"), Extract("ZB-1013"), Extract("Smugglers' Bunker (ZB-1012)"), Extract("Dorms V-Ex"),
        Extract("UN Dorms V-Ex"), Extract("Crossroads", "scav"), Extract("Trailer Park"), Extract("Trailer Park", "scav"),
        Extract("RUAF Roadblock"), Extract("Old Gas Station"),
    };

    private static List<string> Names(IEnumerable<MapExtract> map, params string[] rows)
    {
        var list = new RaidExtractList();
        list.Add(rows.Select(r => Row(r)).ToList(), map.ToList());
        return list.Extracts.Select(e => e.Extract.Name).Order().ToList();
    }

    [Fact]
    public void Add_TellsGatesApartByNumber()
    {
        Assert.Equal(
            new[] { "Cellars", "Courtyard Gate", "Gate 0", "Gate 3", "Med Tent Gate" },
            Names(Factory, "Cellars", "Gate 3", "Gate 0 UL a", "Med Tent Gate .", "Courtyard Gate"));
    }

    [Fact]
    public void Add_KnowsTheGamesOwnNames()
    {
        Assert.Equal(new[] { "UN Roadblock North", "UN Roadblock South" }, Names(Woods, "UN Roadblock", "Northern UN Roadblock ;"));
        Assert.Equal(new[] { "ZB-1011", "ZB-1013" }, Names(Customs, "28-013", "Z8-1011"));
        Assert.Equal(new[] { "Cardinal Parking" }, Names(new[] { Extract("Cardinal Parking") }, "corainal Apartment Complex"));
    }

    [Fact]
    public void Add_IgnoresWhatShowsThroughTheList()
    {
        Assert.Equal(
            new[] { "Bridge V-Ex", "Outskirts", "RUAF Gate" },
            Names(Woods, "RuAFGate =. ; SY. ~", "Bridge v-Ex .", "Outskirts, C"));
    }

    [Fact]
    public void Add_UsesTheOtherReadingWhenTheFirstIsNoGood()
    {
        var list = new RaidExtractList();
        list.Add(new[] { Row("zs-a16e-\"- go", other: "ZB-016") }, Woods);

        Assert.Equal("ZB-016", Assert.Single(list.Extracts).Extract.Name);
    }

    [Fact]
    public void Add_AcceptsAnExtractListedForTheOtherFactionOnlyIfTheNameIsClear()
    {
        Assert.Equal(new[] { "Crossroads" }, Names(Customs, "Crossroads"));

        // A second "UN Roadblock" isn't the Scavs' "RUAF Roadblock".
        Assert.Equal(new[] { "UN Roadblock South" }, Names(Woods, "UN Roadblock ge", "UN Roadblock' ig"));
    }

    [Theory]
    [InlineData(false, "pmc")]
    [InlineData(true, "scav")]
    public void Add_PicksThePlayersFactionWhenTwoShareAName(bool isScav, string faction)
    {
        var list = new RaidExtractList();
        list.Add(new[] { new ExtractListRow("Trailer Park", isScav, IsUncertain: false) }, Customs);

        Assert.Equal(faction, Assert.Single(list.Extracts).Extract.Faction);
    }

    [Fact]
    public void Add_ReportsNamesThatArentOnTheMap()
    {
        var list = new RaidExtractList();
        list.Add(new[] { Row("Cellars"), Row("Brand New Tunnel") }, Factory);

        Assert.Equal("Cellars", Assert.Single(list.Extracts).Extract.Name);
        Assert.Equal(new[] { "Brand New Tunnel" }, list.Unknown);
    }

    [Fact]
    public void Add_CombinesReadingsWhileTheListIsShowing()
    {
        var list = new RaidExtractList();
        list.Add(new[] { Row("Cellars"), Row("%#&") }, Factory);
        list.Add(new[] { Row("Cellars"), Row("Gate 3", isUncertain: true) }, Factory);

        Assert.Equal(new[] { "Cellars", "Gate 3" }, list.Extracts.Select(e => e.Extract.Name));
        Assert.Equal(new[] { false, true }, list.Extracts.Select(e => e.IsUncertain));
        Assert.Empty(list.Unknown);
    }

    [Fact]
    public void Add_KeepsTheListWhenItsOnlyCaughtClosing()
    {
        var list = new RaidExtractList();
        list.Add(new[] { Row("Cellars"), Row("Gate 3"), Row("Gate 0") }, Factory);
        list.OnClosed();
        list.Add(new[] { Row("Cellars") }, Factory);
        list.Add(Array.Empty<ExtractListRow>(), Factory);

        Assert.Equal(3, list.Extracts.Count);
    }

    [Fact]
    public void Add_FollowsTheListWhenItReallyIsShorterLater()
    {
        var list = new RaidExtractList();
        list.Add(new[] { Row("Cellars", isUncertain: true), Row("Gate 3") }, Factory);
        list.OnClosed();
        list.Add(new[] { Row("Gate 3") }, Factory);
        list.Add(new[] { Row("Gate 3") }, Factory);

        Assert.Equal("Gate 3", Assert.Single(list.Extracts).Extract.Name);
    }

    [Fact]
    public void Clear_ForgetsTheLastRaid()
    {
        var list = new RaidExtractList();
        list.Add(new[] { Row("Cellars"), Row("Somewhere New") }, Factory);
        list.Clear();

        Assert.Empty(list.Extracts);
        Assert.Empty(list.Unknown);
    }
}
