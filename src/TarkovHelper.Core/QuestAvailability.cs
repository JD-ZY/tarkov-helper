using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

public static class QuestAvailability
{
    // A task is "available" once every prerequisite task referenced in
    // taskRequirements is in one of the accepted states. Prerequisites that
    // must have FAILED never count as met: failures aren't recorded.
    public static bool IsAvailable(QuestTask task, IReadOnlyDictionary<string, QuestTask> tasksById)
    {
        if (task.IsComplete)
        {
            return false;
        }

        foreach (var requirement in task.TaskRequirements)
        {
            var prereqId = requirement.Task.Id;
            if (prereqId is null)
            {
                continue;
            }

            if (!tasksById.TryGetValue(prereqId, out var prereq) || !IsMet(requirement, prereq))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsMet(TaskStatusRequirement requirement, QuestTask prereq)
    {
        // A finished quest has also been started.
        if (requirement.Status.Contains("active") && (prereq.IsActive || prereq.IsComplete))
        {
            return true;
        }

        return prereq.IsComplete && (requirement.Status.Count == 0 || requirement.Status.Contains("complete"));
    }

    // "What can I do next?": not started yet, and every requirement is met.
    //
    // Quests with a hidden requirement are left out. There are over 150, most
    // with no other requirement listed, so including them told a new level 8
    // character it could start 200 quests.
    public static bool CanStart(QuestTask task, IReadOnlyDictionary<string, QuestTask> tasksById, PlayerCharacter character) =>
        !task.HasHiddenRequirement && MeetsKnownRequirements(task, tasksById, character);

    // Not started, and nothing we know of is in the way.
    public static bool MeetsKnownRequirements(
        QuestTask task, IReadOnlyDictionary<string, QuestTask> tasksById, PlayerCharacter character) =>
        !task.IsActive &&
        IsAvailable(task, tasksById) &&
        task.TraderRequirements.All(r => r.Level <= character.TraderLevel) &&
        (character.Level is not { } level || (task.MinPlayerLevel ?? 0) <= level) &&
        IsForFaction(task, character);

    public static bool IsForFaction(QuestTask task, PlayerCharacter character) =>
        character.Faction is null || task.FactionName is null or "Any" || task.FactionName == character.Faction;

    public static Dictionary<string, QuestTask> IndexById(IEnumerable<QuestTask> tasks) =>
        tasks.Where(t => t.Id is not null).ToDictionary(t => t.Id!, t => t);
}
