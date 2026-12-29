using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TarkovHelper.Core;
using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

// The quest tree: which quests lead to which.
public partial class MainWindow
{
    private const string KappaTree = "For the Kappa container";

    // What the tree is of: a trader's quests, the ones for Kappa, or the way
    // to one quest.
    private QuestTask? _treeTarget;
    private bool _isFillingTree;

    private void SetUpQuestTree()
    {
        QuestTree.Selected += (_, quest) => ShowTreeSelection(quest);
        QuestTree.Opened += (_, quest) => ShowQuest(quest);
        foreach (var (state, name) in new[]
        {
            (QuestState.Finished, "Finished"), (QuestState.Active, "Active"), (QuestState.CanStart, "Can start"), (QuestState.Locked, "Not yet"),
        })
        {
            var color = QuestTreeView.ColorOf(state);
            QuestTreeLegend.Children.Add(new Border
            {
                Width = 9, Height = 9, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 1, 6, 0), VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.FromRgb(color.Red, color.Green, color.Blue)),
            });
            QuestTreeLegend.Children.Add(new TextBlock { Text = name, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center });
        }
    }

    private void OnQuestTreeClick(object sender, RoutedEventArgs e)
    {
        var trader = QuestTraderComboBox.SelectedItem as string;
        ShowQuestTree(null, trader is null or AnyTrader ? SelectedQuest?.Trader.Name : trader);
    }

    private void ShowQuestTree(QuestTask? target, string? trader)
    {
        _treeTarget = target;
        var choices = _allTasks.Select(t => t.Trader.Name).Where(n => n.Length > 0).Distinct().Order().Append(KappaTree).ToList();
        if (target is not null)
        {
            choices.Insert(0, $"The way to {target.Name}");
        }

        _isFillingTree = true;
        var before = QuestTreeComboBox.SelectedItem as string;
        QuestTreeComboBox.ItemsSource = choices;
        QuestTreeComboBox.SelectedItem = target is not null ? choices[0] : choices.Find(c => c == trader) ?? choices.Find(c => c == before) ?? choices[0];
        _isFillingTree = false;
        QuestsNav.IsChecked = true;
        Pages.SelectedItem = QuestTreePage;
        RefreshQuestTree();
    }

    private void OnQuestTreeChoiceChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded && !_isFillingTree)
        {
            RefreshQuestTree();
        }
    }

    private void OnQuestTreeBackClick(object sender, RoutedEventArgs e)
    {
        Pages.SelectedItem = QuestsPage;
        RefreshPage();
    }

    private void RefreshQuestTree()
    {
        if (QuestTreeComboBox.SelectedItem is not string choice)
        {
            return;
        }

        // Quests are loaded again now and then, as new objects.
        var target = _treeTarget?.Id is { } id && choice.EndsWith(_treeTarget.Name, StringComparison.Ordinal) ? _tasksById.GetValueOrDefault(id) : null;
        var isOneTrader = target is null && choice != KappaTree;
        var quests = (target is not null ? QuestAvailability.QuestsBefore(target, _tasksById).Append(target)
                : isOneTrader ? _allTasks.Where(t => t.Trader.Name == choice)
                : _allTasks.Where(t => t.KappaRequired == true))
            .Where(t => QuestAvailability.IsForFaction(t, _character) && (QuestTreeHideCheckBox.IsChecked != true || !t.IsComplete))
            .ToList();
        var shown = quests.Select(q => q.Id).ToHashSet();

        QuestTreeStatusText.Text = $"{quests.Count(q => q.IsComplete)} of {quests.Count} finished";
        QuestTree.Show(Core.QuestTree.Build(quests), StateOf, Describe, target);

        string Describe(QuestTask quest)
        {
            // What it's waiting for that isn't in the picture.
            var other = quest.IsComplete || quest.IsActive ? null : quest.TaskRequirements
                .Where(r => r.Task.Id is not null && !shown.Contains(r.Task.Id) && r.Status is not ["failed"])
                .Select(r => (Requirement: r, Task: _tasksById.GetValueOrDefault(r.Task.Id!)))
                .FirstOrDefault(r => r.Task is not null && !QuestAvailability.IsMet(r.Requirement, r.Task)).Task;
            return other is not null ? $"After {other.Name} ({other.Trader.Name})"
                : string.Join("  ·  ", new[]
                {
                    isOneTrader ? null : quest.Trader.Name,
                    quest.Map?.Name,
                    quest.MinPlayerLevel > 1 ? $"Level {quest.MinPlayerLevel}" : null,
                }.Where(s => !string.IsNullOrEmpty(s)).DefaultIfEmpty("Any map"));
        }
    }

    private QuestState StateOf(QuestTask quest) => quest.IsComplete ? QuestState.Finished
        : quest.IsActive ? QuestState.Active
        : QuestAvailability.CanStart(quest, _tasksById, _character) ? QuestState.CanStart
        : QuestState.Locked;

    private void ShowTreeSelection(QuestTask? quest)
    {
        QuestTreeOpenButton.Visibility = quest is null ? Visibility.Collapsed : Visibility.Visible;
        if (quest is null)
        {
            QuestTreeSelectionText.Text = "Drag to move and scroll to zoom. Click a quest to see what comes before it, double-click to open it.";
            return;
        }

        var before = QuestAvailability.QuestsBefore(quest, _tasksById).Count;
        QuestTreeSelectionText.Text = string.Join("  ·  ", new[]
        {
            quest.Name, quest.Trader.Name,
            StateOf(quest) switch { QuestState.Finished => "Finished", QuestState.Active => "Active", QuestState.CanStart => "Can start now", _ => null },
            before switch { 0 => null, 1 => "1 quest to do first", _ => $"{before} quests to do first" },
            quest.HasHiddenRequirement && !quest.IsActive && !quest.IsComplete ? "Tarkov checks something for it that isn't published" : null,
        }.OfType<string>());
    }

    private void OnQuestTreeOpenClick(object sender, RoutedEventArgs e)
    {
        if (QuestTree.SelectedQuest is { } quest)
        {
            ShowQuest(quest);
        }
    }
}
