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
    public void NeedingFewerForAnotherReason_TakesNothing()
    {
        var stash = new Stash();
        stash.Set("salewa", 5, new[] { Entry(8, "salewa") });

        stash.KeepAllFor(new[] { Entry(4, "salewa") });

        Assert.False(stash.TakeWhatWasHandedIn(new[] { Entry(4, "salewa") }));
        Assert.Equal(5, stash.CountOf("salewa"));
    }

    [Fact]
    public void Keys_StayWhateverHappensToTheKeepList()
    {
        var stash = new Stash();
        stash.Set("key", 1, Array.Empty<KeepListEntry>());

        Assert.False(stash.TakeWhatWasHandedIn(new[] { Entry(8, "salewa") }));
        Assert.True(stash.HasAny(new[] { new Item { Id = "other" }, new Item { Id = "key" } }));
        Assert.False(stash.HasAny(new[] { new Item { Id = "other" } }));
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
    public void AHideoutLevel_IsReadyWithItsItemsStationsAndTraders()
    {
        var level = new HideoutLevel
        {
            Level = 2,
            ItemRequirements =
            {
                new HideoutItemRequirement { Item = new Item { Id = "bolts" }, Count = 3 },
                new HideoutItemRequirement { Item = new Item { Id = "5449016a4bdc2d6f028b456f" }, Count = 50000 },
            },
            StationRequirements = { new HideoutStationRequirement { StationId = "generator", Level = 1 } },
            TraderRequirements = { new HideoutTraderRequirement { TraderName = "Mechanic", Level = 2 } },
        };
        var generator = new HideoutStation { Id = "generator" };
        var character = new PlayerCharacter();
        var stash = new Stash();

        Assert.Equal(HideoutState.Blocked, State());
        generator.CurrentLevel = 1;
        Assert.Equal(HideoutState.Blocked, State());
        character.TraderLevels["Mechanic"] = 2;
        Assert.Equal(HideoutState.NeedsItems, State());
        stash.Set("bolts", 3, Array.Empty<KeepListEntry>());
        Assert.Equal(HideoutState.Ready, State());

        HideoutState State() => HideoutGuide.StateOf(level, new[] { generator }, character, stash);
    }

    [Fact]
    public void HasItemsFor_NeedsEverythingAQuestTakes()
    {
        var quest = new QuestTask
        {
            Name = "Shortage",
            Objectives = { new TaskObjective { Id = "1", Type = "giveItem", Count = 3, Items = { new Item { Id = "salewa", Name = "Salewa" } } } },
        };
        var stash = new Stash();
        Assert.False(stash.HasItemsFor(quest));
        stash.Set("salewa", 2, Array.Empty<KeepListEntry>());
        Assert.False(stash.HasItemsFor(quest));
        stash.Set("salewa", 3, Array.Empty<KeepListEntry>());
        Assert.True(stash.HasItemsFor(quest));
        Assert.False(stash.HasItemsFor(new QuestTask { Name = "Walk" }));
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
