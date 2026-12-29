using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

public class QuestListItem
{
    private readonly bool _hasItems;

    public QuestListItem(QuestTask task, bool hasItems)
    {
        Task = task;
        _hasItems = hasItems;
    }

    public QuestTask Task { get; }
    public string Name => Task.Name;
    public bool IsActive => Task.IsActive;
    public bool IsComplete => Task.IsComplete;

    public string Summary => string.Join("  ·  ", new[]
    {
        Task.Trader.Name,
        Task.Map?.Name ?? "Any map",
        Task.MinPlayerLevel > 1 ? $"Level {Task.MinPlayerLevel}" : null,
        _hasItems ? "you have the items" : null,
    }.OfType<string>().Where(s => s.Length > 0));

    // "2/3" once a step is done. Optional steps don't count: the quest can be
    // finished without them.
    public string Status
    {
        get
        {
            var required = Task.Objectives.Where(o => !o.Optional).ToList();
            return Task.IsComplete ? "Finished"
                : Task.Objectives.Any(o => o.IsComplete) ? $"{required.Count(o => o.IsComplete)}/{required.Count}"
                : string.Empty;
        }
    }
}
