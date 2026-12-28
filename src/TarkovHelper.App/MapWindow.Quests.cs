using System.Windows;
using System.Windows.Controls;
using TarkovHelper.Core;
using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

// The player's active quests: those with something to do on this map in
// full, the rest by name.
public partial class MapWindow
{
    private IReadOnlyCollection<QuestTask> _quests = Array.Empty<QuestTask>();

    // The player ticked a step.
    public event EventHandler<(QuestTask Task, TaskObjective Objective)>? StepDone;

    public void SetQuests(IReadOnlyCollection<QuestTask> quests)
    {
        _quests = quests;
        UpdateQuests();
    }

    private void UpdateQuests()
    {
        QuestPanel.Children.Clear();
        var active = _quests.Where(q => q.IsActive && !q.IsComplete).OrderBy(q => q.Name).ToList();
        if (active.Count == 0)
        {
            AddQuestText("No active quests.");
            return;
        }

        var elsewhere = new List<QuestTask>();
        foreach (var quest in active)
        {
            var steps = _currentMapName is null ? new() : RaidPlanner.StepsLeftOn(quest, _currentMapName);
            if (steps.Count == 0)
            {
                elsewhere.Add(quest);
                continue;
            }

            AddQuestHeading(quest.Name);
            steps.ForEach(s => AddStepCheckBox(quest, s));
        }

        if (elsewhere.Count > 0)
        {
            AddQuestHeading(_currentMapName is null ? "Active quests" : "Nothing to do on this map");
            elsewhere.ForEach(q => AddQuestText($"•  {q.Name}"));
        }
    }

    private void AddQuestText(string text) =>
        QuestPanel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1) });

    private void AddQuestHeading(string text) =>
        QuestPanel.Children.Add(new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            FontWeight = FontWeights.Bold,
            Foreground = System.Windows.Media.Brushes.White,
            Margin = new Thickness(0, 8, 0, 2),
        });

    private void AddStepCheckBox(QuestTask quest, TaskObjective step)
    {
        var box = new System.Windows.Controls.CheckBox
        {
            Content = new TextBlock { Text = RaidPlanner.DescribeObjective(step), TextWrapping = TextWrapping.Wrap },
            Foreground = System.Windows.Media.Brushes.LightGray,
            IsEnabled = quest.Id is not null && step.Id is not null,
            ToolTip = "Tick when it's done",
            Margin = new Thickness(0, 2, 0, 2),
        };
        box.Click += (_, _) => StepDone?.Invoke(this, (quest, step));
        QuestPanel.Children.Add(box);
    }
}
