using TarkovHelper.Core.Position;

namespace TarkovHelper.Core.Models;

// EFT's three session kinds (verified against a real application.log's
// "Session mode: ..." lines). Each is a separate in-game character with its
// own quest progress, and tarkov.dev has separate data for each. Regular and
// PvpSeason used to be merged into one mode here, which mixed quests from a
// player's permanent PvP character into their seasonal one.
public enum GameMode
{
    Regular,
    Pve,
    PvpSeason,
}

public class Trader
{
    public string? Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

public class GameMap
{
    public string? Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string NormalizedName { get; set; } = string.Empty;
}

public class Item
{
    public string? Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? ShortName { get; set; }
}

// An exact in-raid location for an objective, when the game data provides
// one - not every objective has this (e.g. "hand item to trader" doesn't
// happen in-raid at all), only ones tied to a physical spot on a map.
public class ObjectiveZone : MapPoint
{
    public string? MapNormalizedName { get; set; }

    // The area that counts, seen from above. Empty for a spot where an item
    // can be.
    public List<MapPoint> Outline { get; set; } = new();
    public float Top { get; set; }
    public float Bottom { get; set; }

    public bool Contains(PlayerPosition player) =>
        player.Y >= Bottom && player.Y <= Top + PlayerHeight && MapPoint.IsInside(Outline, player.X, player.Z);

    public float Width() =>
        Outline.Count == 0 ? 0 : Math.Max(Outline.Max(p => p.X) - Outline.Min(p => p.X), Outline.Max(p => p.Z) - Outline.Min(p => p.Z));

    private const float PlayerHeight = 1.5f;
}

// TaskObjective is a GraphQL interface; only fields common to every
// implementing type plus TaskObjectiveItem's fields (via inline fragment)
// are modeled here, since "what items do I need" only applies to that one
// objective type. Other type-specific fields (targetNames, etc.) aren't
// needed yet.
public class TaskObjective
{
    public string? Id { get; set; }
    public string Type { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public List<GameMap> Maps { get; set; } = new();
    public bool Optional { get; set; }

    // The items to find, hand over, plant or use, whichever Type it is.
    public List<Item> Items { get; set; } = new();
    public int? Count { get; set; }
    public bool? FoundInRaid { get; set; }

    // Keys needed to get to the objective. Every entry is needed; an entry
    // with several items means any one of them will do.
    public List<List<Item>> RequiredKeys { get; set; } = new();

    // Item placed by a "mark" objective (e.g. an MS2000 Marker).
    public Item? MarkerItem { get; set; }

    // Exact in-raid position(s), when available - most objectives
    // reference a map (see Maps) but not all have a precise spot.
    public List<ObjectiveZone> Zones { get; set; } = new();

    // Who to kill, by the game's own names for them (see BossSpawn.MobIds).
    public List<string> TargetIds { get; set; } = new();

    // For building a weapon: the weapon itself, then everything that has to
    // be on it.
    public List<Item> Parts { get; set; } = new();

    // Also for building a weapon.
    public BuildLimits? Limits { get; set; }

    // What the description leaves out, ready to show: how a weapon has to be
    // built, or which weapons count.
    public List<string> Conditions { get; set; } = new();

    // Local-only tracking state, not from the API. EFT's logs only record
    // whole quests, so this comes from reading the quest screen or from the
    // player ticking the step.
    public bool IsComplete { get; set; }
}

public class TaskStatusRequirement
{
    public TaskRef Task { get; set; } = new();
    public List<string> Status { get; set; } = new();
}

public class TaskRef
{
    public string? Id { get; set; }
}

public class TaskTraderRequirement
{
    public string TraderName { get; set; } = string.Empty;
    public int Level { get; set; }
}

public class QuestTask
{
    public string? Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string NormalizedName { get; set; } = string.Empty;
    public Trader Trader { get; set; } = new();

    // Singular on Task (verified against schema-static.mjs), unlike
    // TaskObjective.Maps which is plural.
    public GameMap? Map { get; set; }

    public int? MinPlayerLevel { get; set; }
    public string? WikiLink { get; set; }
    public bool? KappaRequired { get; set; }
    public List<TaskStatusRequirement> TaskRequirements { get; set; } = new();
    public List<TaskTraderRequirement> TraderRequirements { get; set; } = new();

    // The game also checks something tarkov.dev can't put into words (mostly
    // internal counters), so there's no telling whether the quest is open.
    public bool HasHiddenRequirement { get; set; }

    // "BEAR" or "USEC" for the quests only one side gets, otherwise "Any".
    public string? FactionName { get; set; }
    public List<TaskObjective> Objectives { get; set; } = new();

    // What finishing it gives, ready to show.
    public int Experience { get; set; }
    public List<string> Rewards { get; set; } = new();

    // The same for accepting it.
    public List<string> StartRewards { get; set; } = new();

    // What makes it fail, ready to show, and whether it can be taken again
    // after that.
    public List<string> FailsIf { get; set; } = new();
    public bool CanRestart { get; set; }

    // Some only open a while after the quest before them is finished.
    public int HoursUntilOpen { get; set; }

    public string? PictureLink { get; set; }

    // Something to know about the quest's data, ready to show.
    public string? Note { get; set; }

    // Local-only tracking state, not from the API.
    public bool IsComplete { get; set; }
    public bool IsActive { get; set; }
}
