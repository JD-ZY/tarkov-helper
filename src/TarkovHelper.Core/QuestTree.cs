using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// Row isn't always whole: a quest sits halfway between the ones it leads to.
public record QuestTreeNode(QuestTask Quest, int Column, double Row);

// Which quests lead to which, laid out from left to right.
public class QuestTree
{
    public List<QuestTreeNode> Nodes { get; } = new();

    // Only direct ones: if A leads to B and B to C, "A to C" isn't in here.
    public List<(QuestTreeNode From, QuestTreeNode To)> Links { get; } = new();
    public int Columns => Nodes.Count == 0 ? 0 : Nodes.Max(n => n.Column) + 1;
    public double Rows => Nodes.Count == 0 ? 0 : Nodes.Max(n => n.Row) + 1;

    // Quests that don't lead to or follow from another go in a block below
    // the rest, this many next to each other at least.
    private const int MinColumns = 4;

    public static QuestTree Build(IEnumerable<QuestTask> quests)
    {
        var tree = new QuestTree();
        var byId = quests.Where(q => q.Id is not null).OrderBy(q => q.MinPlayerLevel ?? 0).ThenBy(q => q.Name)
            .DistinctBy(q => q.Id).ToDictionary(q => q.Id!);
        var before = byId.Values.ToDictionary(q => q, q => q.TaskRequirements
            .Where(r => r.Task.Id is not null && r.Task.Id != q.Id && r.Status is not ["failed"] && byId.ContainsKey(r.Task.Id))
            .Select(r => byId[r.Task.Id!]).Distinct().ToList());

        // Everything before a quest, and how many steps back that goes.
        var known = new Dictionary<QuestTask, (HashSet<QuestTask> All, int Column)>();
        (HashSet<QuestTask> All, int Column) Find(QuestTask quest)
        {
            if (known.TryGetValue(quest, out var found))
            {
                return found;
            }

            // Counts as nothing before it while busy, in case the data goes in a circle.
            known[quest] = (new(), 0);
            var all = new HashSet<QuestTask>();
            var column = 0;
            foreach (var previous in before[quest])
            {
                var (further, itsColumn) = Find(previous);
                all.Add(previous);
                all.UnionWith(further);
                column = Math.Max(column, itsColumn + 1);
            }
            return known[quest] = (all, column);
        }

        foreach (var quest in byId.Values)
        {
            Find(quest);
        }
        foreach (var quest in byId.Values)
        {
            var direct = before[quest];
            before[quest] = direct.Where(p => !direct.Exists(other => other != p && known[other].All.Contains(p))).ToList();
        }

        // Each quest is placed next to one it follows from, the furthest along.
        var parent = byId.Values.Where(q => before[q].Count > 0).ToDictionary(q => q, q => before[q].MaxBy(p => known[p].Column)!);
        var children = parent.ToLookup(p => p.Value, p => p.Key);
        var isBefore = before.Values.SelectMany(b => b).ToHashSet();
        var nodes = new Dictionary<QuestTask, QuestTreeNode>();
        var started = new HashSet<QuestTask>();
        var nextRow = 0;
        QuestTreeNode Place(QuestTask quest)
        {
            started.Add(quest);
            var under = children[quest].Where(started.Add).Select(Place).ToList();
            var row = under.Count > 0 ? (under[0].Row + under[^1].Row) / 2 : nextRow++;
            return nodes[quest] = new QuestTreeNode(quest, known[quest].Column, row);
        }

        foreach (var first in byId.Values.Where(q => !parent.ContainsKey(q) && isBefore.Contains(q)))
        {
            Place(first);
        }

        // Only left over if the data goes in a circle.
        foreach (var quest in parent.Keys)
        {
            if (!nodes.ContainsKey(quest))
            {
                Place(quest);
            }
        }

        var width = Math.Max(MinColumns, nodes.Count == 0 ? 0 : nodes.Values.Max(n => n.Column) + 1);
        var loners = byId.Values.Where(q => !nodes.ContainsKey(q)).ToList();
        for (var i = 0; i < loners.Count; i++)
        {
            nodes[loners[i]] = new QuestTreeNode(loners[i], i % width, nextRow + i / width);
        }

        tree.Nodes.AddRange(nodes.Values);
        tree.Links.AddRange(before.SelectMany(b => b.Value.Select(p => (nodes[p], nodes[b.Key]))));
        return tree;
    }
}
