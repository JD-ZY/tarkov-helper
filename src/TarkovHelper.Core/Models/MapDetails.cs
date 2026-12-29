namespace TarkovHelper.Core.Models;

public class MapPoint
{
    public float X { get; set; }

    // Height, for telling which floor it's on.
    public float Y { get; set; }
    public float Z { get; set; }

    // Seen from above. Counts how many edges are crossed going one way.
    public static bool IsInside(IReadOnlyList<MapPoint> outline, float x, float z)
    {
        var isInside = false;
        for (var i = 0; i < outline.Count; i++)
        {
            var (a, b) = (outline[i], outline[(i + 1) % outline.Count]);
            if (a.Z > z != b.Z > z && x < (b.X - a.X) * (z - a.Z) / (b.Z - a.Z) + a.X)
            {
                isInside = !isInside;
            }
        }
        return isInside;
    }
}

// Something with a name in one spot: a switch, a transit, a BTR stop...
public class MapPlace : MapPoint
{
    public string Name { get; set; } = string.Empty;
}

// A door, car boot or the like that needs a key.
public class LockedDoor : MapPoint
{
    public string KeyId { get; set; } = string.Empty;
    public string KeyName { get; set; } = string.Empty;

    // "door", "trunk"...
    public string Type { get; set; } = string.Empty;

    // Stays shut until the power is switched on, key or not.
    public bool NeedsPower { get; set; }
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

    // Some of PvP Season's soldiers have stray spots hundreds of metres from
    // the rest, and one circle around those would cover most of the map.
    public static List<List<MapPoint>> Split(IReadOnlyCollection<MapPoint> spots)
    {
        const float sameAreaMetres = 100;
        const float tooWideMetres = 300;
        if (!spots.Any(a => spots.Any(b => PmcSpawns.Distance(a, b) > tooWideMetres)))
        {
            return new List<List<MapPoint>> { spots.ToList() };
        }

        var areas = new List<List<MapPoint>>();
        foreach (var spot in spots)
        {
            // One spot can join two areas together.
            var near = areas.FindAll(a => a.Exists(s => PmcSpawns.Distance(s, spot) <= sameAreaMetres));
            areas.RemoveAll(near.Contains);
            areas.Add(near.SelectMany(a => a).Append(spot).ToList());
        }
        return areas;
    }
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

    // The game's own names for it and who comes along.
    public List<string> MobIds { get; set; } = new();

    // Empty if it can be anywhere.
    public List<BossLocation> Locations { get; set; } = new();

    // 0 if it isn't known.
    public int Health { get; set; }
    public int HeadHealth { get; set; }
    public int ChestHealth { get; set; }

    // The armour classes it's been seen wearing, lowest first.
    public List<int> BodyArmor { get; set; } = new();
    public List<int> HeadArmor { get; set; } = new();

    // Who comes along. Its own name if it's one of a group.
    public List<BossGuards> Guards { get; set; } = new();
    public string? PictureLink { get; set; }

    // What it often has on it: item ID -> chance in percent.
    public Dictionary<string, double> Loot { get; set; } = new();

    // What it or its guards usually wear or shoot with: item ID -> who does.
    public Dictionary<string, string> Gear { get; set; } = new();
}

public class BossGuards
{
    public string Name { get; set; } = string.Empty;
    public int Min { get; set; }
    public int Max { get; set; }
}

public class MapDetails
{
    public List<HazardZone> Hazards { get; set; } = new();
    public List<BossSpawn> Bosses { get; set; } = new();

    // Where PMC squads can start, and how many PMCs there are ("10-12").
    public List<MapPoint> PmcSpawns { get; set; } = new();
    public string Players { get; set; } = string.Empty;

    // Where ordinary Scavs can turn up, and the ones that stay up high and
    // shoot from far away.
    public List<MapPoint> ScavSpawns { get; set; } = new();
    public List<MapPoint> SniperScavs { get; set; } = new();

    // Item IDs that let a player onto the map at all, like The Lab's keycard.
    public List<string> AccessItems { get; set; } = new();

    // Ways to walk to another map.
    public List<MapPlace> Transits { get; set; } = new();
    public List<LockedDoor> Locks { get; set; } = new();

    // Only one of PvP Season's perks opens these.
    public List<MapPoint> Padlocks { get; set; } = new();

    // Where mortar strikes can land, in seasons that have them.
    public List<HazardZone> MortarZones { get; set; } = new();
    public List<MapPlace> Switches { get; set; } = new();
    public List<MapPlace> MountedGuns { get; set; } = new();
    public List<MapPlace> BtrStops { get; set; } = new();
}
