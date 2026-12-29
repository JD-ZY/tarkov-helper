using TarkovHelper.Core.Maps;

namespace TarkovHelper.Core.Tests;

public class MapNameResolverTests
{
    [Theory]
    [InlineData("bigmap", "customs")]
    [InlineData("factory4_day", "factory")]
    [InlineData("factory4_night", "factory")]
    [InlineData("Woods", "woods")]
    [InlineData("Shoreline", "shoreline")]
    [InlineData("Interchange", "interchange")]
    [InlineData("RezervBase", "reserve")]
    [InlineData("Lighthouse", "lighthouse")]
    [InlineData("TarkovStreets", "streets-of-tarkov")]
    [InlineData("laboratory", "the-lab")]
    [InlineData("laboratory_dark", "the-lab")]
    [InlineData("Sandbox", "ground-zero")]
    [InlineData("Sandbox_high", "ground-zero")]
    [InlineData("Sandbox_start", "ground-zero")]
    [InlineData("Labyrinth", "the-labyrinth")]
    [InlineData("Icebreaker", "icebreaker")]
    [InlineData("Terminal", "terminal")]
    [InlineData("End_of_line", "end-of-the-line")]
    [InlineData("factory_day", "factory")]
    [InlineData("city", "streets-of-tarkov")]
    [InlineData("Shopping_Mall", "interchange")]
    [InlineData("shoreline", "shoreline")]
    [InlineData("woods", "woods")]
    [InlineData("sandbox", "ground-zero")]
    [InlineData("Sandbox_SL", "ground-zero")]
    public void ResolvesKnownNameIds(string nameId, string expectedNormalizedName)
    {
        Assert.Equal(expectedNormalizedName, MapNameResolver.ToNormalizedName(nameId));
    }

    [Theory]
    [InlineData("end-of-the-line", "End of the Line")]
    [InlineData("the-lab", "The Lab")]
    [InlineData("ground-zero-21", "Ground Zero 21+")]
    [InlineData("streets-of-tarkov", "Streets of Tarkov")]
    public void DisplayName_ReadsNaturally(string normalizedName, string expected) =>
        Assert.Equal(expected, MapNames.Display(normalizedName));

    [Fact]
    public void UnknownNameId_ReturnsNull()
    {
        Assert.Null(MapNameResolver.ToNormalizedName("some_unknown_map"));
    }

    [Fact]
    public void LookupIsCaseSensitive_RezervBaseDoesNotMatchLowercase()
    {
        // SPT's internal Id field is capitalized "RezervBase" while the
        // tarkov.dev normalizedName/folder convention is lowercase - these
        // are two different strings and must not be conflated.
        Assert.Null(MapNameResolver.ToNormalizedName("rezervbase"));
    }
}
