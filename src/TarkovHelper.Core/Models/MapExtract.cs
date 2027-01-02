namespace TarkovHelper.Core.Models;

public class MapExtract
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    // "pmc", "scav", or "shared" - verified exhaustive against live data.
    public string Faction { get; set; } = string.Empty;

    // Something the player must hand over to leave here: an item's name, or
    // money (PaidWith, "euros"). The amount is left out because a patch can change it
    // before tarkov.dev catches up.
    public string? RequiredItemName { get; set; }
    public string? PaidWith { get; set; }

    // PvP Season: the UN's soldiers hold it, and don't let their enemies leave.
    public bool IsHeldByUn { get; set; }

    // What else the season asks for here, ready to show. Not from tarkov.dev,
    // see UntarSeason.
    public string? Rule { get; set; }

    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
}
