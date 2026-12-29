using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.Tests;

public class StashTests
{
    private static KeepListEntry Entry(int count, params string[] ids) =>
        new() { Items = ids.Select(i => new Item { Id = i, Name = i }).ToList(), Count = count };

    [Fact]
    public void HandingIn_TakesFromWhatThePlayerHas()
    {
        var stash = new Stash();
        stash.Set("salewa", 5, new[] { Entry(8, "salewa") });

        Assert.False(stash.TakeWhatWasHandedIn(new[] { Entry(8, "salewa") }));
        Assert.True(stash.TakeWhatWasHandedIn(new[] { Entry(5, "salewa") }));
        Assert.Equal(2, stash.CountOf("salewa"));

        // Needing more again gives nothing back, and the last ones go when
        // nothing needs it any more.
        stash.TakeWhatWasHandedIn(new[] { Entry(9, "salewa") });
        Assert.Equal(2, stash.CountOf("salewa"));
        stash.TakeWhatWasHandedIn(Array.Empty<KeepListEntry>());
        Assert.Empty(stash.Items);
    }

    [Fact]
    public void AChoiceOfItems_CountsAllOfThem()
    {
        var keepList = new[] { Entry(1, "ledx"), Entry(4, "ledx", "ophthalmoscope") };
        var stash = new Stash();
        stash.Set("ledx", 1, keepList);
        stash.Set("ophthalmoscope", 2, keepList);

        Assert.Equal(1, stash.CountFor(keepList[0]));
        Assert.Equal(3, stash.CountFor(keepList[1]));
    }

    [Fact]
    public void Counts_AreKeptPerModeAndClearedForANewCharacter()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var repository = new StashRepository(folder);
            var stash = new Stash();
            stash.Set("a", 3, new[] { Entry(3, "a") });
            repository.Save(stash, GameMode.PvpSeason);

            Assert.Equal(3, repository.Load(GameMode.PvpSeason).CountOf("a"));
            Assert.Equal(0, repository.Load(GameMode.Regular).CountOf("a"));
            Assert.False(repository.StartNewCharacter(GameMode.PvpSeason, DateTime.Now.AddHours(-1)));
            Assert.True(repository.StartNewCharacter(GameMode.PvpSeason, DateTime.Now.AddHours(1)));
            Assert.Equal(0, repository.Load(GameMode.PvpSeason).CountOf("a"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
