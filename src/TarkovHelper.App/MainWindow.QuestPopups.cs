using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using TarkovHelper.Core;
using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

// Ticks off quest steps by themselves, from the pop-ups the game shows in the
// corner of the screen when one is finished.
public partial class MainWindow
{
    private const string GameWindowTitle = "EscapeFromTarkov";

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr window, StringBuilder text, int maxCount);

    private readonly QuestPopupTracker _questPopups = new();
    private readonly DispatcherTimer _questPopupTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _isReadingQuestPopups;
    private bool _isInRaid;

    // Steps done only for as long as the player keeps the item. They're shown
    // as done for the rest of the raid but not saved.
    private readonly List<(QuestTask Task, TaskObjective Objective)> _carriedSteps = new();

    // Names of quests that made progress this app couldn't pin down.
    private readonly SortedSet<string> _questsToCheck = new();

    private void StartQuestPopups()
    {
        QuestPopupsCheckBox.IsChecked = _settings.ReadQuestPopups;
        _questPopupTimer.Tick += async (_, _) => await CheckForQuestPopupsAsync();
        _questPopupTimer.IsEnabled = _settings.ReadQuestPopups;
        Closed += (_, _) => _questPopupTimer.Stop();
    }

    private void OnQuestPopupsChanged(object sender, RoutedEventArgs e)
    {
        var isOn = QuestPopupsCheckBox.IsChecked == true;
        _settings.SetReadQuestPopups(isOn);
        _questPopupTimer.IsEnabled = isOn && _questScreenReader is not null;
    }

    private async Task CheckForQuestPopupsAsync()
    {
        if (_isReadingQuestPopups || _screenCapture is not { } capture || _questScreenReader is not { } reader)
        {
            return;
        }

        if (FindGameInFront() is not { } window)
        {
            return;
        }

        _isReadingQuestPopups = true;
        try
        {
            var lines = await Task.Run(() =>
            {
                var (corner, screenHeight) = capture.CaptureBottomRight(window, QuestScreenReader.PopupCorner);
                using (corner)
                {
                    return corner is null ? new List<string>() : reader.ReadPopups(corner, screenHeight);
                }
            });

            ApplyQuestPopups(lines);
        }
        catch (Exception)
        {
            // Tried again in a second. Steps can still be ticked by hand.
        }
        finally
        {
            _isReadingQuestPopups = false;
        }
    }

    // The game's window, if it's the one in front. Nothing else is ever looked
    // at, and there's no work to do while the game isn't being played.
    private static IntPtr? FindGameInFront()
    {
        var window = GetForegroundWindow();
        var title = new StringBuilder(64);
        GetWindowText(window, title, title.Capacity);
        return title.ToString() == GameWindowTitle ? window : null;
    }

    private void ApplyQuestPopups(List<string> lines)
    {
        if (lines.Count == 0 || _allTasksMode != _currentGameMode)
        {
            return;
        }

        foreach (var popup in _questPopups.FindNew(lines, _allTasks, DateTime.Now))
        {
            if (popup.IsWholeQuest)
            {
                OnStepsKnown(popup.Task, popup.Task.Objectives);
                SetSteps(popup.Task, popup.Task.Objectives.Where(o => o.Id is not null).Select(o => (o.Id!, true)).ToList());
                ShowQuestMessage($"{popup.Task.Name}: everything's done. Hand it in to {popup.Task.Trader.Name}.");
                continue;
            }

            var finished = _questPopups.FindFinishedSteps(popup.Task, _isInRaid, _currentMapNormalizedName);
            if (finished.Count == 0)
            {
                _questsToCheck.Add(popup.Task.Name);
                ShowQuestMessage(
                    $"{popup.Task.Name}: you finished a step, but Tarkov doesn't say which one. " +
                    $"Open the quest and press {_itemLookupInputHook?.QuestScreenBinding} when it's safe.");
                continue;
            }

            var carried = finished.Where(o => _isInRaid && QuestPopupTracker.IsLostOnDeath(o)).ToList();
            foreach (var objective in carried)
            {
                objective.IsComplete = true;
                _carriedSteps.Add((popup.Task, objective));
            }

            SetSteps(popup.Task, finished.Except(carried).Select(o => (o.Id!, true)).ToList());
            ShowQuestMessage($"{popup.Task.Name}: ticked off \"{string.Join("\", \"", finished.Select(o => o.Description))}\".");
        }
    }

    private void OnMapStepDone(QuestTask task, TaskObjective objective)
    {
        OnStepsKnown(task, new[] { objective });
        if (_isInRaid && QuestPopupTracker.IsLostOnDeath(objective))
        {
            objective.IsComplete = true;
            _carriedSteps.Add((task, objective));
            OnProgressChanged();
        }
        else
        {
            SetSteps(task, new[] { (objective.Id!, true) });
        }
    }

    private void OnRaidEnded()
    {
        _isInRaid = false;
        _questPopups.ForgetAll();

        // Whether the player got out alive isn't in the logs.
        foreach (var (task, objective) in _carriedSteps)
        {
            objective.IsComplete = false;
            _questsToCheck.Add(task.Name);
        }

        if (_carriedSteps.Count > 0)
        {
            _carriedSteps.Clear();
            OnProgressChanged();
        }

        if (_questsToCheck.Count > 0)
        {
            ShowQuestMessage(
                $"Open these quests in Tarkov and press {_itemLookupInputHook?.QuestScreenBinding} so the app can see what's done: " +
                string.Join(", ", _questsToCheck) + ".");
        }
    }

    // These steps' state is known for certain now, so guesses are dropped.
    private void OnStepsKnown(QuestTask task, IEnumerable<TaskObjective> objectives)
    {
        _questsToCheck.Remove(task.Name);
        _carriedSteps.RemoveAll(c => c.Task == task && objectives.Any(o => o.Id == c.Objective.Id));
        if (task.Id is not null)
        {
            _questPopups.Forget(task.Id);
        }
    }

    private void ForgetQuestPopups()
    {
        _questsToCheck.Clear();
        _carriedSteps.Clear();
        _questPopups.ForgetAll();
    }
}
