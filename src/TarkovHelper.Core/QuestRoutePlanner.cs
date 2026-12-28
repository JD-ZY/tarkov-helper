using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// PlaceCount is how many places on the map would do, or could have the item.
// The route goes to one of them.
public record RouteStep(QuestTask Task, TaskObjective Objective, int PlaceCount);

// HasMines: the straight line here from the previous stop crosses a minefield.
public record RouteStop(MapPoint Place, List<RouteStep> Steps, int Metres, bool HasMines);

// Something the player has to have on them. Ticked by hand: the game doesn't
// record what's in the inventory anywhere this app can read.
public record RouteNeed(string Id, string Text, bool IsKey, bool IsCarried);

public class QuestRoute
{
    public List<RouteStop> Stops { get; } = new();

    // Null if there's nothing to do, or no extract is known.
    public MapExtract? Extract { get; set; }
    public int ExtractMetres { get; set; }
    public bool HasMinesToExtract { get; set; }

    public List<RouteNeed> Needs { get; } = new();

    // Steps that can't be done this raid whatever the player brings.
    public List<string> NotYet { get; } = new();

    // Steps on this map without a place to go to, like kills.
    public List<string> NoSetPlace { get; } = new();

    public int TotalMetres => Stops.Sum(s => s.Metres) + ExtractMetres;
}

// Puts the quest steps the player can really do on this map in a short
// walking order: only steps whose keys and items they have, finding things
// before stashing them, and ending at an extract. Distances are straight
// lines, as there's no data on walls or roads.
public static class QuestRoutePlanner
{
    // Steps this close together are one stop.
    private const double SameStopMetres = 20;

    private sealed class Node
    {
        public required RouteStep Step { get; init; }
        public required List<MapPoint> Places { get; init; }
        public Node? After { get; init; }
    }

    // carried holds the ids of the RouteNeeds the player has. start is null if
    // it isn't known. The route ends at the best of extracts.
    public static QuestRoute Build(
        IEnumerable<QuestTask> tasks,
        string mapNormalizedName,
        IReadOnlySet<string> carried,
        MapPoint? start,
        IReadOnlyCollection<MapExtract> extracts,
        IReadOnlyCollection<HazardZone> hazards)
    {
        var route = new QuestRoute();
        var nodes = new List<Node>();

        foreach (var task in tasks.Where(t => t.IsActive && !t.IsComplete).OrderBy(t => t.Name))
        {
            AddSteps(route, nodes, task, mapNormalizedName, carried);
        }

        var ends = extracts.Select(e => new MapPoint { X = e.X, Z = e.Z }).ToList();
        var order = FindShortOrder(nodes, start, ends);
        if (order.Count == 0)
        {
            return route;
        }

        var (_, places, end) = Measure(order, start, ends);
        var mines = hazards.Where(h => h.Type == "minefield").Select(h => h.Outline).ToList();
        var previous = start;
        for (var i = 0; i < order.Count; i++)
        {
            if (i > 0 && Distance(places[i], route.Stops[^1].Place) <= SameStopMetres)
            {
                route.Stops[^1].Steps.Add(order[i].Step);
                continue;
            }

            route.Stops.Add(new RouteStop(
                places[i], new List<RouteStep> { order[i].Step }, Metres(previous, places[i]), CrossesAny(previous, places[i], mines)));
            previous = places[i];
        }

        if (end is { } index)
        {
            route.Extract = extracts.ElementAt(index);
            route.ExtractMetres = Metres(previous, ends[index]);
            route.HasMinesToExtract = CrossesAny(previous, ends[index], mines);
        }

        return route;
    }

    // Extracts anyone can use without paying, bringing something or another
    // player. Which of them are open this raid isn't in the data.
    public static List<MapExtract> OrdinaryPmcExtracts(IEnumerable<MapExtract> extracts) =>
        extracts.Where(e => e.Faction is "pmc" or "shared" && !e.IsPaid && e.RequiredItemName is null &&
                !new[] { "(co-op)", "(flare)", "v-ex" }.Any(s => e.Name.Contains(s, StringComparison.OrdinalIgnoreCase)))
            .ToList();

    private static void AddSteps(QuestRoute route, List<Node> nodes, QuestTask task, string map, IReadOnlySet<string> carried)
    {
        var added = new Dictionary<TaskObjective, Node>();

        // Finds first, so what they turn up can be stashed later on.
        foreach (var objective in RaidPlanner.StepsLeft(task)
                     .Where(o => !o.Optional && RaidPlanner.MapsFor(task, o).Contains(map))
                     .OrderBy(o => o.Type == "findQuestItem" ? 0 : 1))
        {
            var text = $"{task.Name}: {RaidPlanner.DescribeObjective(objective)}";
            var places = ObjectiveMarkerFactory.ClusterZones(objective.Zones.Where(z => z.MapNormalizedName == map).ToList())
                .Select(c => new MapPoint { X = c.Average(z => z.X), Z = c.Average(z => z.Z) })
                .ToList();

            // Kills depend on who turns up, even where the place is set.
            if (places.Count == 0 || objective.Type is not ("visit" or "findQuestItem" or "plantItem" or "plantQuestItem" or "mark" or "useItem"))
            {
                route.NoSetPlace.Add(text);
                continue;
            }

            TaskObjective? find = null;
            if (objective.Type == "plantQuestItem" && objective.QuestItemId is { } questItem)
            {
                find = task.Objectives.Find(o => o.Type == "findQuestItem" && o.QuestItemId == questItem);
                if (find is { IsComplete: false } && !RaidPlanner.MapsFor(task, find).Contains(map))
                {
                    route.NotYet.Add($"{text}. First: {find.Description}");
                    continue;
                }
            }

            var needs = NeedsFor(task, objective, find is not null, carried);
            foreach (var need in needs.Where(n => route.Needs.All(known => known.Id != n.Id)))
            {
                route.Needs.Add(need);
            }

            // Without the find itself (it may need a key) there's nothing to stash.
            var findNode = find is { IsComplete: false } ? added.GetValueOrDefault(find) : null;
            if (needs.All(n => n.IsCarried) && (find is not { IsComplete: false } || findNode is not null))
            {
                added[objective] = new Node { Step = new RouteStep(task, objective, places.Count), Places = places, After = findNode };
                nodes.Add(added[objective]);
            }
        }
    }

    private static List<RouteNeed> NeedsFor(QuestTask task, TaskObjective objective, bool isFoundInQuest, IReadOnlySet<string> carried)
    {
        var needs = new List<RouteNeed>();
        foreach (var key in objective.RequiredKeys.Where(k => k.Count > 0))
        {
            var id = "key:" + string.Join(",", key.Select(k => k.Id).Order(StringComparer.Ordinal));
            needs.Add(new RouteNeed(id, RaidPlanner.ChoiceName(key), true, carried.Contains(id)));
        }

        // One tick per step, not per item: someone with a single marker can
        // say which step it's for.
        var items = RaidPlanner.ItemsFor(objective);
        var name = items.Count > 0 ? RaidPlanner.ChoiceName(items)
            : objective.Type == "plantQuestItem" && !isFoundInQuest ? "The quest item"
            : null;
        if (name is not null)
        {
            var id = $"item:{task.Id}:{objective.Id}";
            var amount = objective.Count > 1 ? $"{objective.Count}x " : string.Empty;
            needs.Add(new RouteNeed(id, $"{amount}{name}, for {task.Name}: {objective.Description}", false, carried.Contains(id)));
        }

        return needs;
    }

    // Exact answers take too long with many steps, so: put each step where it
    // adds the least, then keep moving and reversing stretches while that
    // makes it shorter.
    private static List<Node> FindShortOrder(List<Node> nodes, MapPoint? start, List<MapPoint> ends)
    {
        var order = new List<Node>();
        foreach (var node in nodes)
        {
            order = Enumerable.Range(0, order.Count + 1)
                .Select(i => order.Take(i).Append(node).Concat(order.Skip(i)).ToList())
                .Where(IsAllowed)
                .MinBy(o => Measure(o, start, ends).Metres)!;
        }

        if (order.Count < 2)
        {
            return order;
        }

        var best = Measure(order, start, ends).Metres;
        while (Neighbours(order).Where(IsAllowed)
                   .Select(o => (Order: o, Measure(o, start, ends).Metres))
                   .MinBy(o => o.Metres) is var next && next.Metres < best - 0.01)
        {
            (order, best) = next;
        }

        return order;
    }

    private static IEnumerable<List<Node>> Neighbours(List<Node> order)
    {
        for (var from = 0; from < order.Count; from++)
        {
            for (var length = 1; from + length <= order.Count; length++)
            {
                var stretch = order.GetRange(from, length);
                var rest = order.Take(from).Concat(order.Skip(from + length)).ToList();
                var reversed = Enumerable.Reverse(stretch).ToList();
                yield return rest.Take(from).Concat(reversed).Concat(rest.Skip(from)).ToList();

                for (var to = 0; length <= 3 && to <= rest.Count; to++)
                {
                    yield return rest.Take(to).Concat(stretch).Concat(rest.Skip(to)).ToList();
                }
            }
        }
    }

    private static bool IsAllowed(List<Node> order) =>
        order.Select((node, i) => node.After is null || order.IndexOf(node.After) is var at && at >= 0 && at < i).All(ok => ok);

    // The shortest way to walk this order, picking the best place for each step.
    private static (double Metres, List<MapPoint> Places, int? End) Measure(List<Node> order, MapPoint? start, List<MapPoint> ends)
    {
        var layers = order.Select(n => n.Places).ToList();
        if (order.Count > 0 && ends.Count > 0)
        {
            layers.Add(ends);
        }
        if (layers.Count == 0)
        {
            return (0, new(), null);
        }

        var metres = layers[0].Select(p => start is null ? 0 : Distance(start, p)).ToArray();
        var cameFrom = new List<int[]>();
        for (var layer = 1; layer < layers.Count; layer++)
        {
            var next = new double[layers[layer].Count];
            var from = new int[next.Length];
            for (var i = 0; i < next.Length; i++)
            {
                next[i] = double.MaxValue;
                for (var j = 0; j < metres.Length; j++)
                {
                    var total = metres[j] + Distance(layers[layer - 1][j], layers[layer][i]);
                    if (total < next[i])
                    {
                        (next[i], from[i]) = (total, j);
                    }
                }
            }
            metres = next;
            cameFrom.Add(from);
        }

        var shortest = metres.Min();
        var choice = Array.IndexOf(metres, shortest);
        var choices = new int[layers.Count];
        for (var layer = layers.Count - 1; layer >= 0; layer--)
        {
            choices[layer] = choice;
            choice = layer > 0 ? cameFrom[layer - 1][choice] : 0;
        }

        return (shortest, order.Select((n, i) => n.Places[choices[i]]).ToList(), layers.Count > order.Count ? choices[^1] : null);
    }

    private static double Distance(MapPoint a, MapPoint b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Z - b.Z, 2));

    private static int Metres(MapPoint? from, MapPoint to) => from is null ? 0 : (int)Math.Round(Distance(from, to));

    private static bool CrossesAny(MapPoint? from, MapPoint to, List<List<MapPoint>> outlines) =>
        from is not null && outlines.Any(o => o.Select((corner, i) => Crosses(from, to, corner, o[(i + 1) % o.Count])).Any(c => c));

    private static bool Crosses(MapPoint a, MapPoint b, MapPoint c, MapPoint d)
    {
        static double Side(MapPoint p, MapPoint q, MapPoint r) =>
            ((double)q.X - p.X) * ((double)r.Z - p.Z) - ((double)q.Z - p.Z) * ((double)r.X - p.X);

        return Side(a, b, c) * Side(a, b, d) < 0 && Side(c, d, a) * Side(c, d, b) < 0;
    }
}
