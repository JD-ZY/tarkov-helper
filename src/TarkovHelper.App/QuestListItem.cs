using System.ComponentModel;
using System.Runtime.CompilerServices;
using TarkovHelper.Core;
using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

public class QuestListItem : INotifyPropertyChanged
{
    private bool _isComplete;

    public QuestListItem(QuestTask task)
    {
        Task = task;
        _isComplete = task.IsComplete;
    }

    public QuestTask Task { get; }

    public string Name => Task.Name;
    public string TraderName => Task.Trader.Name;
    public string MapName => Task.Map?.Name ?? "Any map";
    public int? MinPlayerLevel => Task.MinPlayerLevel > 0 ? Task.MinPlayerLevel : null;
    public bool IsActive => Task.IsActive;

    // "2/3" once a step is done. Optional steps don't count: the quest can be
    // finished without them.
    public string Steps
    {
        get
        {
            var required = Task.Objectives.Where(o => !o.Optional).ToList();
            return !Task.IsComplete && Task.Objectives.Any(o => o.IsComplete)
                ? $"{required.Count(o => o.IsComplete)}/{required.Count}"
                : string.Empty;
        }
    }

    public string ItemsNeeded => string.Join("; ", KeepList.ItemsUsedUp(Task).Select(use =>
        $"{use.Count}x {RaidPlanner.ChoiceName(use.Items)}" + (use.FoundInRaid ? " (FIR)" : string.Empty)));

    public bool IsComplete
    {
        get => _isComplete;
        set
        {
            if (_isComplete == value)
            {
                return;
            }

            _isComplete = value;
            Task.IsComplete = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
