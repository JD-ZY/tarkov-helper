using TarkovHelper.Core;

namespace TarkovHelper.App;

public class KeepListRow
{
    public KeepListRow(KeepListEntry entry, Stash stash, IEnumerable<string> howToGet)
    {
        HowToGet = string.Join("\n", howToGet);
        Entry = entry;
        Have = stash.CountFor(entry);
    }

    public KeepListEntry Entry { get; }

    // The first one, if any of several will do.
    public string? ItemId => Entry.Items[0].Id;
    public string Name => Entry.Name;
    public int Count => Entry.Count;
    public int Have { get; }
    public int Missing => Math.Max(0, Count - Have);
    public bool HasEnough => Missing == 0;

    // With a choice of items it isn't clear which one to count, so those are
    // counted on their own pages.
    public bool CanCount => Entry.Items.Count == 1;
    public string FoundInRaid => Entry.FoundInRaidCount == 0 ? string.Empty
        : Entry.FoundInRaidCount == Entry.Count ? "All"
        : $"{Entry.FoundInRaidCount} of them";
    public string NeededFor => string.Join(", ", Entry.Quests.Concat(Entry.Hideout));
    public string HowToGet { get; }
}
