namespace TarkovHelper.Core.Models;

public class MapPoint
{
    public float X { get; set; }
    public float Z { get; set; }
}

public class HazardZone
{
    // "minefield", "sniper" or "hazard" (The Labyrinth's traps).
    public string Type { get; set; } = string.Empty;
    public List<MapPoint> Outline { get; set; } = new();
}

public class BossLocation
{
    // Internal zone name (e.g. "ZoneDormitory"), the same for every boss that uses it.
    public string Zone { get; set; } = string.Empty;

    // Chance of finding the boss here, 0-1: already includes the chance that
    // it's in the raid at all.
    public double Chance { get; set; }
    public List<MapPoint> Positions { get; set; } = new();
}

public class BossSpawn
{
    public string Name { get; set; } = string.Empty;

    // 0-1.
    public double Chance { get; set; }

    // Only turns up if something in the raid sets it off, like a switch.
    public bool IsTriggered { get; set; }

    // 0 if it's there from the start.
    public int FromMinutes { get; set; }

    // Empty if it can be anywhere.
    public List<BossLocation> Locations { get; set; } = new();
}

public class MapDetails
{
    public int RaidMinutes { get; set; }
    public List<HazardZone> Hazards { get; set; } = new();
    public List<BossSpawn> Bosses { get; set; } = new();

    // Where PMC squads can start, and how many PMCs there are ("10-12").
    public List<MapPoint> PmcSpawns { get; set; } = new();
    public string Players { get; set; } = string.Empty;
}
