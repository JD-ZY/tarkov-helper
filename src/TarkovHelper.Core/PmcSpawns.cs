using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

public static class PmcSpawns
{
    // tarkov.dev lists a spot per squad member, so five in a bunch are one
    // place to start from.
    private const float SameGroupMetres = 25;

    // In 34 of 40 real raids the first screenshot was within 5m of a listed
    // spot. Further away than this, the player has moved on.
    private const float OwnSpawnMetres = 60;

    public static List<MapPoint> Group(IEnumerable<MapPoint> spots)
    {
        var groups = new List<List<MapPoint>>();
        foreach (var spot in spots)
        {
            var group = groups.Find(g => Distance(g[0], spot) <= SameGroupMetres);
            if (group is null)
            {
                groups.Add(group = new List<MapPoint>());
            }
            group.Add(spot);
        }

        return groups.Select(g => new MapPoint { X = g.Average(p => p.X), Y = g.Average(p => p.Y), Z = g.Average(p => p.Z) }).ToList();
    }

    // The spawn the player started from, given where they were first seen.
    public static MapPoint? FindOwn(IEnumerable<MapPoint> spawns, MapPoint firstSeen) =>
        spawns.MinBy(s => Distance(s, firstSeen)) is { } nearest && Distance(nearest, firstSeen) <= OwnSpawnMetres ? nearest : null;

    public static float Distance(MapPoint a, MapPoint b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));
}
