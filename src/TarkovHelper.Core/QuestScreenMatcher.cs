using System.Text.RegularExpressions;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// One objective row read off the game's quest screen. IsComplete is null
// when the row's colour and its tick don't agree.
public readonly record struct QuestScreenRow(string Text, bool? IsComplete);

public class QuestScreenMatch
{
    public required QuestTask Task { get; init; }

    // Steps whose state could be read with confidence.
    public List<(TaskObjective Objective, bool IsComplete)> Steps { get; } = new();

    // Rows on screen that couldn't be tied to exactly one step.
    public int UnreadRows { get; set; }
}

// Works out which quest is open on the game's quest screen, and which of its
// steps are done, from imperfectly read text. Anything ambiguous is left out
// rather than guessed: a step wrongly marked done disappears from the map.
public static class QuestScreenMatcher
{
    // Text read from real screens was within 5% of tarkov.dev's wording.
    private const double MinSimilarity = 0.85;

    // textAbove is every line above the first row, top to bottom. The quest's
    // name is in there, but so are its neighbours' names in the task list.
    public static QuestScreenMatch? Match(
        IEnumerable<QuestTask> tasks, IReadOnlyCollection<QuestScreenRow> rows, IReadOnlyList<string> textAbove)
    {
        var readable = rows.Select(r => r with { Text = NormalizeStep(r.Text) }).Where(r => r.Text.Length > 0).ToList();
        var lines = textAbove.Select(l => $" {Normalize(l)} ").ToList();

        // Different quests share steps such as "Hand over the information",
        // so the name decides between quests that fit the rows equally well.
        // The open quest's name is the one closest to its steps.
        var best = tasks
            .Where(t => t.Id is not null)
            .Select(t => (Task: t, Rows: readable.Count(r => ClosestSteps(t, r.Text).Count > 0)))
            .Where(c => c.Rows > 0)
            .Select(c => (c.Task, Rank: (c.Rows, Line: FindNameLine(lines, c.Task.Name), c.Task.IsActive)))
            .GroupBy(c => c.Rank)
            .MaxBy(g => g.Key)?
            .ToList();

        if (best is not { Count: 1 })
        {
            return null;
        }

        // Daily tasks aren't in the data, but have steps worded like those of
        // real quests. So without the name (it can be scrolled off), only a
        // quest being done right now that explains several rows will do.
        var (task, (matchedRows, nameLine, _)) = best[0];
        if (matchedRows * 2 < readable.Count ||
            (nameLine < 0 && (matchedRows < 2 || matchedRows < readable.Count || !task.IsActive)))
        {
            return null;
        }

        var match = new QuestScreenMatch { Task = task };
        var found = readable.Select(r => (r.IsComplete, Steps: ClosestSteps(match.Task, r.Text))).ToList();
        match.UnreadRows = rows.Count - readable.Count + found.Count(f => f.Steps.Count == 0);

        // Some quests have several steps with the same wording. The game
        // doesn't list steps in tarkov.dev's order, so which is which can't
        // be told - unless all of them are on screen in the same state.
        foreach (var group in found.Where(f => f.Steps.Count > 0).GroupBy(f => string.Join(',', f.Steps.Select(s => s.Id))))
        {
            var steps = group.First().Steps;
            var states = group.Select(g => g.IsComplete).Distinct().ToList();
            if (states is [{ } isComplete] && group.Count() == steps.Count)
            {
                match.Steps.AddRange(steps.Select(s => (s, isComplete)));
            }
            else
            {
                match.UnreadRows += group.Count();
            }
        }

        return match;
    }

    // Quest names can also turn up in the story text, so only a line with
    // little else on it counts.
    private static int FindNameLine(List<string> lines, string questName)
    {
        var name = $" {Normalize(questName)} ";
        return lines.FindLastIndex(l => l.Contains(name) && l.Length <= name.Length + 25);
    }

    // The steps whose wording is closest to the text: usually one, several
    // when they tie, none when nothing is close enough.
    private static List<TaskObjective> ClosestSteps(QuestTask task, string text)
    {
        var closest = new List<TaskObjective>();
        var smallest = int.MaxValue;
        foreach (var objective in task.Objectives.Where(o => o.Id is not null))
        {
            var wording = NormalizeStep(objective.Description);
            var allowed = (int)(wording.Length * (1 - MinSimilarity));
            var distance = Math.Min(EditDistance(wording, text, allowed), EditDistance(wording, WithoutIcon(text), allowed));
            if (wording.Length == 0 || distance > allowed || distance > smallest)
            {
                continue;
            }

            if (distance < smallest)
            {
                closest.Clear();
                smallest = distance;
            }
            closest.Add(objective);
        }

        return closest;
    }

    // The game adds "(Optional)" in front of a step and a counter ("3/5")
    // after it. tarkov.dev's wording has neither.
    private static string NormalizeStep(string text)
    {
        var words = Normalize(Regex.Replace(text, @"\d+\s*/\s*\d+\W*$", string.Empty));
        const string optional = "optional ";
        return words.IndexOf(optional, StringComparison.Ordinal) is >= 0 and < 8 and var start ? words[(start + optional.Length)..] : words;
    }

    // Each row starts with an icon, which tends to get read as a few letters.
    private static string WithoutIcon(string text) =>
        text.IndexOf(' ') is > 0 and <= 3 and var end ? text[(end + 1)..] : text;

    internal static string Normalize(string text) =>
        string.Join(' ', Regex.Split(Regex.Replace(text.ToLowerInvariant(), @"['’‘`]", string.Empty), @"[^\p{L}\p{N}]+")
            .Where(w => w.Length > 0));

    // Doesn't bother working it out when it's bound to be over the limit.
    internal static int EditDistance(string a, string b, int limit)
    {
        if (Math.Abs(a.Length - b.Length) > limit)
        {
            return int.MaxValue;
        }

        var previous = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var current = new int[b.Length + 1];
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                current[j] = Math.Min(
                    Math.Min(current[j - 1], previous[j]) + 1,
                    previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            }
            previous = current;
        }

        return previous[b.Length];
    }
}
