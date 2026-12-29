namespace TarkovHelper.Core.Models;

public class ItemAmount
{
    public string ItemId { get; set; } = string.Empty;
    public int Count { get; set; }
}

// Turning items into another item: a trader's barter or a hideout craft.
public class ItemTrade
{
    public bool IsCraft { get; set; }

    // The trader or hideout station, and the level it takes.
    public string Source { get; set; } = string.Empty;
    public int Level { get; set; }
    public string? RequiredQuestName { get; set; }

    // Only for crafts.
    public int DurationSeconds { get; set; }

    public List<ItemAmount> Needs { get; set; } = new();
    public ItemAmount Gives { get; set; } = new();
}
