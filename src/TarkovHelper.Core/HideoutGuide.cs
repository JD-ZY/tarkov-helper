using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

public enum HideoutState
{
    // Another station or a trader has to come up first.
    Blocked,

    // Only items are missing.
    NeedsItems,
    Ready,
}

// Which hideout upgrades the player can build now.
public static class HideoutGuide
{
    public static bool IsMet(HideoutStationRequirement requirement, IEnumerable<HideoutStation> stations) =>
        stations.FirstOrDefault(s => s.Id == requirement.StationId) is not { } station || station.CurrentLevel >= requirement.Level;

    public static bool IsMet(HideoutTraderRequirement requirement, PlayerCharacter character) =>
        character.LevelWith(requirement.TraderName) >= requirement.Level;

    // Money isn't counted, so it's taken to be there.
    public static bool HasEnough(HideoutItemRequirement requirement, Stash stash) =>
        KeepList.IsCurrency(requirement.Item.Id) || stash.CountOf(requirement.Item.Id) >= requirement.Count;

    public static HideoutState StateOf(HideoutLevel level, IReadOnlyCollection<HideoutStation> stations, PlayerCharacter character, Stash stash) =>
        level.StationRequirements.Exists(r => !IsMet(r, stations)) || level.TraderRequirements.Exists(r => !IsMet(r, character)) ? HideoutState.Blocked
            : level.ItemRequirements.TrueForAll(r => HasEnough(r, stash)) ? HideoutState.Ready
            : HideoutState.NeedsItems;
}
