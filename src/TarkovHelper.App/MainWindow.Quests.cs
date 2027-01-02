using System.Windows;
using System.Windows.Controls;
using TarkovHelper.Core;
using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

// The quests page: the list, and everything about the one that's picked.
public partial class MainWindow
{
    private sealed record MapChoice(string Label, string? NormalizedName);

    private const string AnyTrader = "Every trader";
    private bool _isFillingQuestFilters;

    private void ShowQuestStatus()
    {
        var missingCount = _repository.CountActiveIdsMissingFrom(_allTasks, _allTasksMode);
        var activeCount = _allTasks.Count(t => t.IsActive && !t.IsComplete);
        var forKappa = _allTasks.Where(t => t.KappaRequired == true).ToList();
        StatusText.Text = $"{activeCount} active and {_allTasks.Count(t => t.IsComplete)} finished in {ModeName(_allTasksMode)}" +
            (forKappa.Count > 0 ? $", {forKappa.Count(t => t.IsComplete)} of {forKappa.Count} for Kappa" : string.Empty) +
            (missingCount > 0 ? $". {missingCount} more you've accepted aren't in tarkov.dev's data." : string.Empty);
    }

    private void FillQuestFilters()
    {
        _isFillingQuestFilters = true;
        var trader = QuestTraderComboBox.SelectedItem as string;
        var traders = _allTasks.Select(t => t.Trader.Name).Where(n => n.Length > 0).Distinct().Order().Prepend(AnyTrader).ToList();
        QuestTraderComboBox.ItemsSource = traders;
        QuestTraderComboBox.SelectedItem = trader is not null && traders.Contains(trader) ? trader : AnyTrader;

        var map = (QuestMapComboBox.SelectedItem as MapChoice)?.NormalizedName;
        var maps = _allTasks.SelectMany(MapsOf).Distinct().Order()
            .Select(m => new MapChoice(MapNames.Display(m), m))
            .Prepend(new MapChoice("Every map", null))
            .ToList();
        QuestMapComboBox.ItemsSource = maps;
        QuestMapComboBox.SelectedItem = maps.Find(m => m.NormalizedName == map) ?? maps[0];
        _isFillingQuestFilters = false;
    }

    private static IEnumerable<string> MapsOf(QuestTask task) =>
        task.Objectives.SelectMany(o => o.Maps).Append(task.Map)
            .OfType<GameMap>()
            .Select(m => m.NormalizedName)
            .Where(n => n.Length > 0)
            .Select(MapNames.BaseName);

    private void OnFilterChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded && !_isFillingQuestFilters)
        {
            ApplyFilter();
        }
    }

    private void ApplyFilter()
    {
        if (!_isLoaded)
        {
            return;
        }

        var query = SearchBox.Text.Trim();
        var trader = QuestTraderComboBox.SelectedItem as string;
        var map = (QuestMapComboBox.SelectedItem as MapChoice)?.NormalizedName;
        var isNext = NextQuestsButton.IsChecked == true;

        var tasks = _allTasks.Where(t =>
            (query.Length == 0 || (t.KappaRequired == true && query.Equals("kappa", StringComparison.OrdinalIgnoreCase)) || t.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                t.Objectives.Any(o => o.Description.Contains(query, StringComparison.OrdinalIgnoreCase))) &&
            (trader is null or AnyTrader || t.Trader.Name == trader) &&
            (map is null || MapsOf(t).Contains(map)) &&
            (HideCompleteCheckBox.IsChecked != true || !t.IsComplete));

        tasks = ActiveQuestsButton.IsChecked == true ? tasks.Where(t => t.IsActive)
            : isNext ? tasks.Where(t => QuestAvailability.CanStart(t, _tasksById, _character))
            : tasks.Where(t => QuestAvailability.IsForFaction(t, _character));

        var items = tasks
            .OrderByDescending(t => t.IsActive)
            .ThenBy(t => t.MinPlayerLevel ?? 0)
            .ThenBy(t => t.Name)
            .Select(t => new QuestListItem(t, _stash.HasItemsFor(t)))
            .ToList();

        // The rows are rebuilt every time, so carry the selection (and with
        // it the details) over by quest.
        var selectedId = (QuestList.SelectedItem as QuestListItem)?.Task.Id;
        QuestList.ItemsSource = items;
        QuestList.SelectedItem = selectedId is not null ? items.Find(i => i.Task.Id == selectedId) : null;

        NoQuestsText.Text = items.Count > 0 ? string.Empty
            : _allTasks.Exists(t => t.IsActive) || ActiveQuestsButton.IsChecked != true ? "Nothing matches those filters."
            : "No active quests yet. Accept one from a trader in Tarkov and it shows up here by itself.";

        CountText.Text = $"{items.Count} {(items.Count == 1 ? "quest" : "quests")}";
        if (isNext)
        {
            var hidden = _allTasks.Count(t =>
                t.HasHiddenRequirement && QuestAvailability.MeetsKnownRequirements(t, _tasksById, _character));
            CountText.Text += $". {hidden} more might be open too: Tarkov checks something for them that isn't published, " +
                "so the trader's own list in game is the final word.";
        }
    }

    // Shows a quest from anywhere in the app, whatever the filters are.
    private void ShowQuest(QuestTask task)
    {
        _isFillingQuestFilters = true;
        SearchBox.Text = string.Empty;
        QuestTraderComboBox.SelectedItem = AnyTrader;
        QuestMapComboBox.SelectedIndex = 0;
        HideCompleteCheckBox.IsChecked = !task.IsComplete;
        (task.IsActive ? ActiveQuestsButton : AllQuestsButton).IsChecked = true;
        _isFillingQuestFilters = false;

        QuestsNav.IsChecked = true;
        Pages.SelectedItem = QuestsPage;
        ApplyFilter();
        SelectQuestRow(task);
    }

    private void SelectQuestRow(QuestTask task)
    {
        if (QuestList.Items.OfType<QuestListItem>().FirstOrDefault(i => i.Task == task) is { } row)
        {
            QuestList.SelectedItem = row;
            QuestList.ScrollIntoView(row);
        }
    }

    private QuestTask? SelectedQuest => (QuestList.SelectedItem as QuestListItem)?.Task;

    private void OnQuestSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var task = SelectedQuest;
        NoQuestText.Visibility = task is null ? Visibility.Visible : Visibility.Collapsed;
        QuestDetailsPanel.Visibility = task is null ? Visibility.Collapsed : Visibility.Visible;
        if (task is null)
        {
            return;
        }

        QuestDetailsName.Text = task.Name;
        WebPicture.SetLink(QuestDetailsPicture, task.PictureLink);
        QuestDetailsSummary.Text = string.Join("  ·  ", new[]
        {
            task.Trader.Name,
            task.Map?.Name ?? "Any map",
            task.MinPlayerLevel > 1 ? $"Level {task.MinPlayerLevel}+" : null,
            task.FactionName is "BEAR" or "USEC" ? $"{task.FactionName} only" : null,
            task.KappaRequired == true ? "Needed for Kappa" : null,
            task.IsComplete ? "Finished" : task.IsActive ? "Active" : null,
        }.Where(s => !string.IsNullOrEmpty(s)));
        QuestWikiButton.Visibility = task.WikiLink is not null ? Visibility.Visible : Visibility.Collapsed;
        QuestMapButton.Visibility = !task.IsComplete && FindMapFor(task) is not null ? Visibility.Visible : Visibility.Collapsed;
        QuestActiveButton.Content = task.IsActive ? "Not accepted after all" : "I've accepted this";
        QuestActiveButton.Visibility = task.Id is not null && !task.IsComplete ? Visibility.Visible : Visibility.Collapsed;
        QuestDoneButton.Content = task.IsComplete ? "Not finished after all" : "Mark as finished";
        QuestDoneButton.Visibility = task.Id is not null ? Visibility.Visible : Visibility.Collapsed;

        QuestDetailsBody.Children.Clear();
        if (task.Note is { } note)
        {
            AddText(QuestDetailsBody, note, "DimBrush");
        }
        if (task.IsComplete)
        {
            AddSection(QuestDetailsBody, "Steps", task.Objectives.Select(RaidPlanner.DescribeObjective));
        }
        else if (task.Objectives.Count > 0)
        {
            AddStepCheckBoxes(task);
            AddLinks(QuestDetailsBody, "Keys needed", task.Objectives.Where(o => !o.IsComplete)
                .SelectMany(o => o.RequiredKeys)
                .Where(k => k.Count > 0)
                .DistinctBy(RaidPlanner.ChoiceName)
                .Select(k => (RaidPlanner.ChoiceName(k) + (_stash.HasAny(k) ? ", you have it" : string.Empty), (Action)(() => ShowItem(k[0].Id)))));
            AddLinks(QuestDetailsBody, "How to build it", task.Objectives.Where(o => !o.IsComplete && o.Limits is not null && o.Parts.Count > 0)
                .Select(o => ($"Show parts for a {o.Parts[0].Name} that passes", (Action)(() => ShowBuildFor(o.Parts[0].Id, o)))));
            AddLinks(QuestDetailsBody, "Weapon and parts", task.Objectives.Where(o => !o.IsComplete)
                .SelectMany(o => o.Parts)
                .Select(i => (i.Name, (Action)(() => ShowItem(i.Id)))));
            AddLinks(QuestDetailsBody, "Items used up", KeepList.ItemsUsedUp(task)
                .Select(use => (
                    $"{use.Count}x {RaidPlanner.ChoiceName(use.Items)}" + (use.FoundInRaid ? " (found in raid)" : string.Empty) +
                        (use.Items.Sum(i => _stash.CountOf(i.Id)) is > 0 and var have ? $", you have {have}" : string.Empty),
                    (Action)(() => ShowItem(use.Items[0].Id)))));
        }

        if (!task.IsComplete && task.FailsIf.Count > 0)
        {
            AddSection(QuestDetailsBody, "Fails if", task.FailsIf
                .Append(task.CanRestart ? "You can take it again if that happens." : "It can't be taken again after that."));
        }

        if (!task.IsActive && !task.IsComplete)
        {
            AddLinks(QuestDetailsBody, "Quests to do first", task.TaskRequirements
                .Select(r => (Requirement: r, Task: r.Task.Id is not null ? _tasksById.GetValueOrDefault(r.Task.Id) : null))
                .Where(p => p.Task is not null && !QuestAvailability.IsMet(p.Requirement, p.Task))
                .Select(p => (
                    p.Task!.Name + (p.Requirement.Status.Contains("active") ? " (accepting it is enough)"
                        : p.Requirement.Status is ["failed"] ? " (this one has to fail)" : string.Empty),
                    (Action)(() => ShowQuest(p.Task)))));
            if (QuestAvailability.QuestsBefore(task, _tasksById).Count is var before and > 1)
            {
                AddText(QuestDetailsBody, $"{before} quests in all, counting the ones before those", "DimBrush");
                AddLink(QuestDetailsBody, "Show the way there", () => ShowQuestTree(task, null));
            }
            AddSection(QuestDetailsBody, "Also needed to start it", task.TraderRequirements
                .Select(r => $"{r.TraderName} at loyalty level {r.Level}")
                .Concat(task.HoursUntilOpen > 0 ? new[] { $"A wait of {task.HoursUntilOpen} hours after the quest before it" } : Array.Empty<string>())
                .Concat(task.HasHiddenRequirement ? new[] { "Something Tarkov checks but doesn't publish" } : Array.Empty<string>()));
        }

        if (!task.IsComplete)
        {
            AddSection(QuestDetailsBody, task.IsActive ? "Given when you accepted it" : "Given when you accept it", task.StartRewards);
        }
        AddSection(QuestDetailsBody, "Rewards", (task.Experience > 0 ? new[] { $"{task.Experience:N0} XP" } : Array.Empty<string>()).Concat(task.Rewards));
        AddLinks(QuestDetailsBody, "Leads to", _allTasks
            .Where(t => t.TaskRequirements.Exists(r => r.Task.Id == task.Id) && QuestAvailability.IsForFaction(t, _character))
            .Select(t => (t.Name, (Action)(() => ShowQuest(t)))));
    }

    // A map with a known spot for one of the steps left, or failing that any
    // map the quest is on.
    private static string? FindMapFor(QuestTask task)
    {
        var left = task.Objectives.Where(o => !o.IsComplete).ToList();
        return left.SelectMany(o => o.Zones).Select(z => z.MapNormalizedName)
            .Concat(left.SelectMany(o => o.Maps).Select(m => m.NormalizedName))
            .Append(task.Map?.NormalizedName)
            .FirstOrDefault(n => !string.IsNullOrEmpty(n)) is { } name ? MapNames.BaseName(name) : null;
    }

    private void OnQuestMapClick(object sender, RoutedEventArgs e)
    {
        if (SelectedQuest is { } task && FindMapFor(task) is { } map)
        {
            _map.PickMap(map);
            ShowMap();
        }
    }

    private void OnQuestWikiClick(object sender, RoutedEventArgs e) => OpenWebPage(SelectedQuest?.WikiLink);

    private void OnQuestActiveClick(object sender, RoutedEventArgs e)
    {
        if (SelectedQuest is not { Id: not null } task)
        {
            return;
        }

        SetQuestActive(task, !task.IsActive);
        OnProgressChanged();
    }

    private void SetQuestActive(QuestTask task, bool isActive)
    {
        _repository.SetTaskActive(task.Id!, isActive, _allTasksMode);
        task.IsActive = isActive;
        if (isActive)
        {
            // The repository does the same with the saved copy.
            task.IsComplete = false;
            task.Objectives.ForEach(o => o.IsComplete = false);
        }
        ShowQuestStatus();
    }

    private void OnQuestDoneClick(object sender, RoutedEventArgs e)
    {
        if (SelectedQuest is not { Id: { } id } task)
        {
            return;
        }

        task.IsComplete = !task.IsComplete;
        _repository.SetTaskComplete(id, task.IsComplete, _allTasksMode);

        // The repository does the same with the saved copy.
        task.IsActive &= !task.IsComplete;
        ShowQuestStatus();
        OnProgressChanged();
    }
}
