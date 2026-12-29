using System.Windows;
using System.Windows.Controls;
using TarkovHelper.Core;
using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;
using TarkovHelper.Core.Position;

namespace TarkovHelper.App;

// The player's active quests: those with something to do on this map in
// full, the rest by name.
public partial class MapView
{
    private IReadOnlyCollection<QuestTask> _quests = Array.Empty<QuestTask>();

    private Stash _stash = new();

    public void SetStash(Stash stash)
    {
        _stash = stash;
        UpdateQuests();
        UpdateMarkers();
    }

    private string DescribeKeys(List<Item> keys) => $"Needs {RaidPlanner.ChoiceName(keys)}" + (_stash.HasAny(keys) ? " (you have it)" : string.Empty);

    // The player ticked a step.
    public event EventHandler<(QuestTask Task, TaskObjective Objective)>? StepDone;

    // By map, for the list of maps.
    private Dictionary<string, int> _questCounts = new();

    public void SetQuests(IReadOnlyCollection<QuestTask> quests)
    {
        _quests = quests;
        var counts = RaidPlanner.CountQuestsByMap(quests);
        if (counts.Count != _questCounts.Count || counts.Except(_questCounts).Any())
        {
            _questCounts = counts;
            PopulateMapSelector();
        }
        UpdateQuests();
        UpdateBosses();
        UpdateMarkers();
    }

    private void UpdateQuests()
    {
        QuestPanel.Children.Clear();
        var active = _quests.Where(q => q.IsActive && !q.IsComplete).OrderBy(q => q.Name).ToList();
        if (active.Count == 0)
        {
            AddQuestText("No active quests. They show up here by themselves when you accept one in game.");
            return;
        }

        var position = PositionOnShownMap;
        var onMap = active
            .Select(q => (Quest: q, Steps: (_currentMapName is null ? new() : RaidPlanner.StepsLeftOn(q, _currentMapName))
                .Select(s => (Step: s, Place: NearestPlaceFor(s))).ToList()))
            .ToList();
        foreach (var (quest, steps) in onMap.Where(q => q.Steps.Count > 0)
            .OrderBy(q => position is { } from ? q.Steps.Min(s => s.Place is { } p ? p.DistanceFrom(from) : float.MaxValue) : 0))
        {
            AddQuestHeading(quest.Name);
            foreach (var (step, place) in steps)
            {
                AddStep(quest, step, place);
            }
        }

        var elsewhere = onMap.Where(q => q.Steps.Count == 0).Select(q => q.Quest).ToList();

        if (elsewhere.Count > 0)
        {
            AddQuestHeading(_currentMapName is null ? "Active quests" : "Nothing to do on this map");
            elsewhere.ForEach(q => AddQuestText(q.Name));
        }
    }

    // Of the places on this map where a step can be done. Null if it isn't
    // tied to one.
    private ObjectivePlace? NearestPlaceFor(TaskObjective step)
    {
        var places = _currentMapName is null ? new() : ObjectiveMarkerFactory.PlacesFor(step, _currentMapName);
        return PositionOnShownMap is { } position ? places.MinBy(p => p.DistanceFrom(position)) : places.FirstOrDefault();
    }

    // For the small map on top of the game.
    public (string Quest, string Distance, string Step)? NearestQuestStep
    {
        get
        {
            if (PositionOnShownMap is not { } position || _currentMapName is not { } map)
            {
                return null;
            }

            var nearest = ObjectiveMarkerFactory.BuildForMap(_quests, map)
                .MinBy(m => m.Place.DistanceFrom(position));
            if (nearest is null)
            {
                return null;
            }

            var step = nearest.ObjectiveDescription.Replace($" on {MapNames.Display(map)}", string.Empty);
            return (nearest.QuestName, nearest.Place.DescribeFrom(position),
                string.Join("\n", nearest.Keys.Select(k => DescribeKeys(k)).Prepend(step)));
        }
    }

    // For the card the player can bring up in a raid. Null without a map.
    public RaidBriefing? DescribeRaid() => _currentMapName is not { } map ? null
        : RaidBriefing.DuringRaid(_quests, map, PositionOnShownMap,
            PositionOnShownMap is null ? Array.Empty<string>() : _currentExtracts.Take(3).Select(e => $"{e.Distance}: {e.Name}"), _stash.HasAny);

    private void AddQuestText(string text) =>
        QuestPanel.Children.Add(new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (System.Windows.Media.Brush)FindResource("DimBrush"),
            Margin = new Thickness(0, 2, 0, 2),
        });

    private void AddQuestHeading(string text) =>
        QuestPanel.Children.Add(new TextBlock
        {
            Text = text,
            Style = (Style)FindResource("SectionTitle"),
            Margin = new Thickness(0, QuestPanel.Children.Count == 0 ? 0 : 14, 0, 4),
        });

    private void AddStep(QuestTask quest, TaskObjective step, ObjectivePlace? place)
    {
        var box = new CheckBox
        {
            Content = new TextBlock { Text = RaidPlanner.DescribeObjective(step), TextWrapping = TextWrapping.Wrap },
            IsEnabled = quest.Id is not null && step.Id is not null,
            ToolTip = "Tick when it's done",
            Margin = new Thickness(0, 3, 0, 3),
        };
        box.Click += (_, _) => StepDone?.Invoke(this, (quest, step));
        QuestPanel.Children.Add(box);

        foreach (var keys in step.RequiredKeys.Where(k => k.Count > 0))
        {
            QuestPanel.Children.Add(new TextBlock
            {
                Text = DescribeKeys(keys),
                TextWrapping = TextWrapping.Wrap,
                Foreground = (System.Windows.Media.Brush)FindResource(_stash.HasAny(keys) ? "DimBrush" : "WarnBrush"),
                Margin = new Thickness(26, 0, 0, 2),
            });
        }

        if (place is not null)
        {
            var floor = CurrentCalibration is null ? null : FloorAt(place.X, place.Y, place.Z);
            var link = new Button
            {
                Content = (PositionOnShownMap is { } position ? place.DescribeFrom(position) : "Show on the map") +
                    (floor is null ? string.Empty : $", {floor.Name}"),
                Style = (Style)FindResource("LinkButton"),
                Margin = new Thickness(26, 0, 0, 4),
            };
            link.Click += (_, _) =>
            {
                ShowFloor(floor);
                LookAt(place, 250);
            };
            QuestPanel.Children.Add(link);
        }
    }
}
