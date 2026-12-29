namespace TarkovHelper.Core.Tests;

public class QuickSearchTests
{
    private static readonly SearchEntry[] Entries =
    {
        new("Customs", null, "Map", 1),
        new("Dorm room 206 key", "Dorm 206", "Item", 2),
        new("TerraGroup Labs access keycard", "Access", "Item", 3),
        new("Graphics card", "GPU", "Item", 4),
        new("Shooter Born in Heaven", null, "Quest", 5),
        new("The Tarkov Shooter - Part 1", null, "Quest", 6),
        new("Trailer Park", null, "Extract", 7),
        new("Trailer park portable cabin key", "TP key", "Item", 8),
    };

    private static List<int> Find(string query, int max = 10) => QuickSearch.Find(Entries, query, max).Select(e => (int)e.Target).ToList();

    [Fact]
    public void ShortNames_Count() => Assert.Equal(new[] { 4 }, Find("gpu"));

    [Fact]
    public void WordsCanBeAnywhereAndInAnyOrder()
    {
        Assert.Equal(new[] { 2 }, Find("206 dorm"));
        Assert.Equal(new[] { 3 }, Find(" labs  keycard "));
    }

    [Fact]
    public void BestMatchesComeFirst()
    {
        Assert.Equal(new[] { 5, 6 }, Find("shooter"));
        Assert.Equal(new[] { 7, 8 }, Find("trailer park"));

        // A word that starts with it, before one that only has it inside.
        Assert.Equal(new[] { 4, 3 }, Find("card"));
    }

    [Fact]
    public void NothingTyped_FindsNothing()
    {
        Assert.Empty(Find("  "));
        Assert.Empty(Find("zzz"));
        Assert.Equal(new[] { 2 }, Find("key", max: 1));
    }
}
