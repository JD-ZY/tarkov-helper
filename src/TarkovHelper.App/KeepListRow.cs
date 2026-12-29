using TarkovHelper.Core;

namespace TarkovHelper.App;

public class KeepListRow
{
    public KeepListRow(KeepListEntry entry) => Entry = entry;

    public KeepListEntry Entry { get; }

    // The first one, if any of several will do.
    public string? ItemId => Entry.Items[0].Id;
    public string Name => Entry.Name;
    public int Count => Entry.Count;
    public string FoundInRaid => Entry.FoundInRaidCount == 0 ? string.Empty
        : Entry.FoundInRaidCount == Entry.Count ? "All"
        : $"{Entry.FoundInRaidCount} of them";
    public string Quests => string.Join(", ", Entry.Quests);
    public string Hideout => string.Join(", ", Entry.Hideout);
}
