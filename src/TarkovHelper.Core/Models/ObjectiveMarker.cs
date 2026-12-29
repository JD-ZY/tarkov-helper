using TarkovHelper.Core.Position;

namespace TarkovHelper.Core.Models;

// Where a step can be done. The point itself is the spot in the middle.
public class ObjectivePlace : MapPoint
{
    // All of them, close to each other.
    public List<ObjectiveZone> Spots { get; init; } = new();

    public bool Contains(PlayerPosition player) => Spots.Any(s => s.Contains(player));

    // In metres. Being somewhere in an area that covers half the map doesn't
    // make that step the nearest one.
    public float DistanceFrom(PlayerPosition player)
    {
        var nearest = NearestTo(player);
        return Spots.Exists(s => s.Width() < 150 && s.Contains(player)) ? 0
            : MathF.Sqrt(MathF.Pow(nearest.X - player.X, 2) + MathF.Pow(nearest.Z - player.Z, 2));
    }

    public string DescribeFrom(PlayerPosition player) =>
        Contains(player) ? "You're in the right place" : RelativePosition.Of(NearestTo(player), player).Text;

    private ObjectiveZone NearestTo(PlayerPosition player) => Spots.MinBy(s => MathF.Pow(s.X - player.X, 2) + MathF.Pow(s.Z - player.Z, 2))!;
}

public class ObjectiveMarker
{
    public required string QuestName { get; init; }
    public required string ObjectiveDescription { get; init; }

    // What opens the way to it. Any one of each list will do.
    public List<List<Item>> Keys { get; init; } = new();
    public required ObjectivePlace Place { get; init; }
}

public static class ObjectiveMarkerFactory
{
    // Zones within this world-space distance of each other are treated as
    // "the same spot" and collapsed into a single marker, rather than
    // showing overlapping/redundant markers for what's practically one
    // location (e.g. a findQuestItem objective's multiple candidate spawn
    // positions clustered around the same room). Chosen as a few times a
    // typical room/building footprint (~7-15 world units per the real
    // "size" fields seen in objective zone data) without merging genuinely
    // distinct spawn areas on opposite sides of a map.
    private const float ClusterDistance = 40f;

    // Unfinished steps of active quests only - completed ones are
    // no longer relevant to show on the map.
    public static List<ObjectiveMarker> BuildForMap(IEnumerable<QuestTask> tasks, string mapNormalizedName)
    {
        var markers = new List<ObjectiveMarker>();

        foreach (var task in tasks)
        {
            if (!task.IsActive || task.IsComplete)
            {
                continue;
            }

            foreach (var objective in task.Objectives.Where(o => !o.IsComplete))
            {
                markers.AddRange(PlacesFor(objective, mapNormalizedName).Select(place => new ObjectiveMarker
                {
                    QuestName = task.Name,
                    ObjectiveDescription = objective.Description,
                    Keys = objective.RequiredKeys,
                    Place = place,
                }));
            }
        }

        return markers;
    }

    // Where a step can be done on a map, or empty if nothing says.
    public static List<ObjectivePlace> PlacesFor(TaskObjective objective, string mapNormalizedName) =>
        ClusterZones(objective.Zones.Where(z => z.MapNormalizedName == mapNormalizedName).ToList())
            .Select(PlaceOf)
            .ToList();

    // One of the real spots: their average can be 15 metres from all of them,
    // in a different room or in the street outside.
    private static ObjectivePlace PlaceOf(List<ObjectiveZone> zones)
    {
        var center = new ObjectiveZone { X = zones.Average(z => z.X), Z = zones.Average(z => z.Z) };
        var middle = zones.MinBy(z => Distance(z, center))!;
        return new ObjectivePlace { X = middle.X, Y = middle.Y, Z = middle.Z, Spots = zones };
    }

    // Simple greedy clustering: each zone joins the first existing cluster
    // within ClusterDistance of ANY of its members, else starts a new one.
    // Not globally optimal, but objective zone counts per task are small
    // (single digits) so this is more than fast enough, and greedy behavior
    // is easy to reason about for this data shape (a handful of tight
    // groups, not a dense scatter needing real spatial clustering).
    internal static List<List<ObjectiveZone>> ClusterZones(List<ObjectiveZone> zones)
    {
        var clusters = new List<List<ObjectiveZone>>();

        foreach (var zone in zones)
        {
            var joined = false;
            foreach (var cluster in clusters)
            {
                if (cluster.Any(member => Distance(member, zone) <= ClusterDistance))
                {
                    cluster.Add(zone);
                    joined = true;
                    break;
                }
            }

            if (!joined)
            {
                clusters.Add(new List<ObjectiveZone> { zone });
            }
        }

        return clusters;
    }

    private static float Distance(ObjectiveZone a, ObjectiveZone b)
    {
        var dx = a.X - b.X;
        var dz = a.Z - b.Z;
        return MathF.Sqrt(dx * dx + dz * dz);
    }
}
