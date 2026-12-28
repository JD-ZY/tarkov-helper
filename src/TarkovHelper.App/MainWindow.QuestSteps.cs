using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using OpenCvSharp;
using TarkovHelper.Core;
using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

// Which steps of a quest are done. EFT doesn't record that anywhere this app
// can read, so it comes from the player: by pressing a key while the quest is
// open in game, or by ticking steps in the quest's details.
public partial class MainWindow
{
    private QuestScreenReader? _questScreenReader;
    private bool _isReadingQuestScreen;

    private void StartQuestScreenHotkey(GlobalInputHook inputHook)
    {
        _questScreenReader = new QuestScreenReader(TessdataPath);
        Closed += (_, _) => _questScreenReader.Dispose();

        if (_settings.QuestScreenBinding is { } savedBinding)
        {
            inputHook.QuestScreenBinding = ParseSavedBinding(savedBinding);
        }

        StartQuestPopups();
        StartExtractList();
        inputHook.QuestScreenActivated += async (_, _) => await ReadQuestScreenAsync();
        ShowQuestScreenHotkey();
    }

    private void ShowQuestScreenHotkey() =>
        QuestScreenHotkeyButton.Content = $"Read quest screen: {_itemLookupInputHook?.QuestScreenBinding}";

    private void OnChangeQuestScreenHotkeyClick(object sender, RoutedEventArgs e)
    {
        if (_itemLookupInputHook is not { } inputHook)
        {
            return;
        }

        QuestScreenHotkeyButton.Content = "Press any key or click...";
        QuestScreenHotkeyButton.IsEnabled = false;
        inputHook.CaptureNextInput(captured => Dispatcher.Invoke(() =>
        {
            inputHook.QuestScreenBinding = captured;
            _settings.SetQuestScreenBinding(
                captured.Kind.ToString(), captured.KeyCode, captured.MouseButtonValue.ToString(), captured.Modifier.ToString());
            ShowQuestScreenHotkey();
            QuestScreenHotkeyButton.IsEnabled = true;
        }));
    }

    private async Task ReadQuestScreenAsync()
    {
        if (_isReadingQuestScreen || _screenCapture is null || _questScreenReader is not { } reader)
        {
            return;
        }

        _isReadingQuestScreen = true;
        try
        {
            // Let the key press through to the game before doing any work.
            await Dispatcher.Yield(DispatcherPriority.Background);

            using var screen = _screenCapture.CaptureScreenAt(System.Windows.Forms.Cursor.Position);
            if (screen is null)
            {
                ShowQuestScreenResult("Couldn't capture the screen. Try again.", success: false);
                return;
            }

            await ApplyQuestScreenAsync(screen, reader);
        }
        catch (Exception ex)
        {
            ShowQuestScreenResult($"Couldn't read the quest screen: {ex.Message}", success: false);
        }
        finally
        {
            _isReadingQuestScreen = false;
        }
    }

    // Internal so it can be tried on a saved picture instead of the screen.
    internal async Task ApplyQuestScreenAsync(Mat screen, QuestScreenReader reader)
    {
        var mode = _allTasksMode;
        var tasks = _allTasks.Where(t => t.IsActive || QuestAvailability.IsForFaction(t, _character)).ToList();

        // Takes about a second, so not on the UI thread.
        var match = await Task.Run(() =>
        {
            var (rows, textAbove) = reader.Read(screen);
            var result = QuestScreenMatcher.Match(tasks, rows, textAbove);
            if (result is null || result.UnreadRows > 0)
            {
                // Shows what went wrong if a player reports it. Stays on this PC.
                var folder = Path.Combine(_appDataFolder, "diagnostics");
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(Path.Combine(folder, "last-quest-screen.png"), screen.ImEncode(".png"));
            }

            return result;
        });

        // The list may have been reloaded in the meantime, for the same
        // character or another one.
        var task = match is not null && mode == _allTasksMode ? _allTasks.Find(t => t.Id == match.Task.Id) : null;
        if (match is null || task is null)
        {
            ShowQuestScreenResult(
                "No quest recognised on the screen your mouse is on. Open the quest in Tarkov so its name and steps are both showing, " +
                "then press the key again. Daily and weekly tasks aren't supported.", success: false);
            return;
        }

        OnStepsKnown(task, match.Steps.Select(s => s.Objective));
        SetSteps(task, match.Steps.Select(s => (s.Objective.Id!, s.IsComplete)).ToList());

        if (QuestGrid.Items.OfType<QuestListItem>().FirstOrDefault(i => i.Task == task) is { } row)
        {
            QuestGrid.SelectedItem = row;
            QuestGrid.ScrollIntoView(row);
        }

        var done = match.Steps.Count(s => s.IsComplete);
        ShowQuestScreenResult(
            $"{task.Name}: read {match.Steps.Count} {(match.Steps.Count == 1 ? "step" : "steps")}, {done} done." +
            (match.UnreadRows > 0 ? $" Couldn't be sure about {match.UnreadRows} more, so tick those yourself if they're done." : string.Empty) +
            (_questsToCheck.Count > 0 ? $" Still to check: {string.Join(", ", _questsToCheck)}." : string.Empty),
            success: match.UnreadRows == 0);
    }

    // The game is usually in front, so there's a sound as well. The window
    // stays where it is: the player may be going through several quests.
    private void ShowQuestScreenResult(string message, bool success)
    {
        ShowQuestMessage(message);
        (success ? SystemSounds.Asterisk : SystemSounds.Hand).Play();
    }

    private void ShowQuestMessage(string message)
    {
        QuestScreenBannerText.Text = message;
        QuestScreenBanner.Visibility = Visibility.Visible;
    }

    private void SetSteps(QuestTask task, IReadOnlyCollection<(string ObjectiveId, bool IsComplete)> steps)
    {
        _repository.SetObjectivesComplete(task.Id!, steps, _allTasksMode);
        foreach (var (objectiveId, isComplete) in steps)
        {
            task.Objectives.First(o => o.Id == objectiveId).IsComplete = isComplete;
        }

        OnProgressChanged();
    }

    private void AddStepCheckBoxes(QuestTask task)
    {
        AddHeading(QuestDetailsBody, "Steps (tick what you've done)");
        foreach (var objective in task.Objectives)
        {
            var checkBox = new System.Windows.Controls.CheckBox
            {
                Content = new TextBlock { Text = RaidPlanner.DescribeObjective(objective), TextWrapping = TextWrapping.Wrap },
                IsChecked = objective.IsComplete,
                IsEnabled = task.Id is not null && objective.Id is not null,
                Margin = new Thickness(0, 2, 0, 2),
            };
            checkBox.Click += (_, _) =>
            {
                OnStepsKnown(task, new[] { objective });
                SetSteps(task, new[] { (objective.Id!, checkBox.IsChecked == true) });
            };
            QuestDetailsBody.Children.Add(checkBox);
        }
    }
}
