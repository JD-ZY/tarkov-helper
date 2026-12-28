using System.Text.RegularExpressions;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// A quest pop-up from the corner of the game's screen: either the whole quest
// is done, or one of its steps - the game doesn't say which.
public readonly record struct QuestPopup(QuestTask Task, bool IsWholeQuest);

// Makes sense of the pop-ups the game shows when quest progress is made:
//   "Task Tigr Safari is ready to be completed"
//   "Subtask completed: Big Sale"
// A step is only named when it can't be any other one. Marking the wrong step
// done would take it off the map while it still needs doing.
public class QuestPopupTracker
{
    // A pop-up is read many times while it's showing, sometimes with a miss
    // in between. Too long a wait can only lose a second step finished right
    // after the first; too short would count one step twice.
    private static readonly TimeSpan SamePopupWindow = TimeSpan.FromSeconds(10);

    private readonly Dictionary<(string TaskId, bool IsWholeQuest), (int Count, DateTime LastSeen)> _showing = new();

    // Per quest, what each unexplained pop-up could have been about.
    private readonly Dictionary<string, List<HashSet<string>>> _unexplained = new();

    // The pop-ups in these lines of text that weren't there before.
    public List<QuestPopup> FindNew(IEnumerable<string> lines, IReadOnlyCollection<QuestTask> tasks, DateTime now)
    {
        foreach (var gone in _showing.Where(s => now - s.Value.LastSeen > SamePopupWindow).Select(s => s.Key).ToList())
        {
            _showing.Remove(gone);
        }

        var found = new List<QuestPopup>();
        foreach (var group in lines.Select(l => Read(l, tasks)).OfType<QuestPopup>().GroupBy(p => (p.Task.Id!, p.IsWholeQuest)))
        {
            var before = _showing.GetValueOrDefault(group.Key).Count;
            found.AddRange(group.Skip(before));
            _showing[group.Key] = (Math.Max(before, group.Count()), now);
        }

        return found;
    }

    private static QuestPopup? Read(string line, IReadOnlyCollection<QuestTask> tasks)
    {
        var step = Regex.Match(line, @"\bsub\s?task comp\w*\W+(?<name>.+)$", RegexOptions.IgnoreCase);
        var quest = Regex.Match(line, @"\btask\s*(?<name>.+?)\s*is\s*ready\s*to\s*be", RegexOptions.IgnoreCase);
        var name = QuestScreenMatcher.Normalize((step.Success ? step : quest).Groups["name"].Value);
        if (name.Length == 0)
        {
            return null;
        }

        // Only a quest being done can make progress. Two that are equally
        // close ("Part 1" and "Part 2" with the number misread) are neither.
        var closest = tasks
            .Where(t => t is { Id: not null, IsActive: true, IsComplete: false })
            .Select(t => (Task: t, Name: QuestScreenMatcher.Normalize(t.Name)))
            .Select(t => (t.Task, Distance: QuestScreenMatcher.EditDistance(t.Name, name, t.Name.Length / 7), Limit: t.Name.Length / 7))
            .Where(t => t.Distance <= t.Limit)
            .GroupBy(t => t.Distance)
            .MinBy(g => g.Key)?
            .ToList();

        return closest is { Count: 1 } ? new QuestPopup(closest[0].Task, !step.Success) : null;
    }

    // Which steps a "Subtask completed" pop-up shows to be done. Empty when
    // there's more than one it could be. map is null when it isn't known.
    public List<TaskObjective> FindFinishedSteps(QuestTask task, bool isInRaid, string? map)
    {
        // These two traders are met in raids, so items can be handed over there.
        var isTraderInRaid = task.Trader.Name is "Lightkeeper" or "BTR Driver";
        var candidates = isInRaid && !isTraderInRaid
            ? RaidPlanner.StepsLeftOn(task, map)
            : task.Objectives.Where(o => !o.IsComplete).ToList();
        if (candidates.Count == 0 || candidates.Any(o => o.Id is null))
        {
            return new();
        }

        if (!_unexplained.TryGetValue(task.Id!, out var unexplained))
        {
            _unexplained[task.Id!] = unexplained = new();
        }
        unexplained.Add(candidates.Select(o => o.Id!).ToHashSet());

        // Each step finishes once, so as many pop-ups as there are steps they
        // could be about means all of those are done. Not so for items: one
        // can be dropped and picked up again.
        var carried = task.Objectives.Where(IsLostOnDeath).Select(o => o.Id!).ToHashSet();
        var settled = unexplained.Find(ids =>
            unexplained.Count(other => other.IsSubsetOf(ids)) >= ids.Count && (ids.Count == 1 || !ids.Overlaps(carried)));
        if (settled is null)
        {
            return new();
        }

        unexplained.RemoveAll(ids => ids.IsSubsetOf(settled));
        unexplained.ForEach(ids => ids.ExceptWith(settled));
        return task.Objectives.Where(o => o.Id is not null && settled.Contains(o.Id)).ToList();
    }

    // Once a quest's steps have been set some other way, what earlier
    // pop-ups could have meant no longer holds.
    public void Forget(string taskId) => _unexplained.Remove(taskId);

    public void ForgetAll() => _unexplained.Clear();

    // "Find" steps are done while the player has the item, and dying loses it.
    public static bool IsLostOnDeath(TaskObjective objective) => objective.Type is "findItem" or "findQuestItem";
}
