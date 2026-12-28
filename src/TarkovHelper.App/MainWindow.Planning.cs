using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using TarkovHelper.Core;
using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

// The parts of the main window that work out what to do next from quests,
// hideout and character: quest details, raid plan, keep list and the
// player's level/faction.
public partial class MainWindow
{
    private PlayerCharacter _character = new();
    private bool _isShowingCharacter;
    private Dictionary<string, List<MapExtract>> _extractsByMap = new();
    private List<KeepListEntry> _keepList = new();

    // Everything derived from quest, hideout or character progress. Called
    // after any of them changes.
    private void OnProgressChanged()
    {
        ApplyFilter();
        UpdateObjectiveMarkers();
        RefreshKeepList();
        RefreshRaidPlan();
        ApplyAmmoFilter();
    }

    private async Task LoadExtractsAsync()
    {
        try
        {
            _extractsByMap = await _extractRepository.LoadExtractsAsync();
            RefreshRaidPlan();
        }
        catch (Exception)
        {
            // The raid plan is still useful without extracts, and says so.
        }
    }

    private void ShowCharacter()
    {
        _character = _characterRepository.Load(_currentGameMode);

        _isShowingCharacter = true;
        PlayerLevelBox.Text = _character.Level?.ToString() ?? string.Empty;
        FactionComboBox.SelectedIndex = _character.Faction switch { "BEAR" => 1, "USEC" => 2, _ => 0 };
        TraderLevelComboBox.SelectedIndex = Math.Clamp(_character.TraderLevel, 1, 4) - 1;
        _isShowingCharacter = false;
    }

    private void OnCharacterChanged(object sender, RoutedEventArgs e)
    {
        // Also raised while the window is being built and by ShowCharacter.
        if (_isShowingCharacter || !IsLoaded)
        {
            return;
        }

        _character.Level = int.TryParse(PlayerLevelBox.Text, out var level) && level > 0 ? level : null;
        _character.Faction = FactionComboBox.SelectedIndex switch { 1 => "BEAR", 2 => "USEC", _ => null };
        _character.TraderLevel = TraderLevelComboBox.SelectedIndex + 1;
        _characterRepository.Save(_character, _currentGameMode);
        OnProgressChanged();
    }

    private void OnQuestSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if ((QuestGrid.SelectedItem as QuestListItem)?.Task is not { } task)
        {
            QuestDetailsPanel.Visibility = Visibility.Collapsed;
            return;
        }

        QuestDetailsName.Text = task.Name;
        QuestDetailsSummary.Text = string.Join("  ·  ", new[]
        {
            task.Trader.Name,
            task.Map?.Name ?? "Any map",
            task.MinPlayerLevel > 1 ? $"Level {task.MinPlayerLevel}+" : null,
            task.FactionName is "BEAR" or "USEC" ? $"{task.FactionName} only" : null,
        }.Where(s => !string.IsNullOrEmpty(s)));

        QuestDetailsBody.Children.Clear();
        if (task.IsComplete)
        {
            AddSection(QuestDetailsBody, "Objectives", task.Objectives.Select(RaidPlanner.DescribeObjective));
        }
        else
        {
            AddStepCheckBoxes(task);
        }
        AddSection(QuestDetailsBody, "Keys needed", task.Objectives.Where(o => !o.IsComplete).SelectMany(o => o.RequiredKeys)
            .Where(k => k.Count > 0).Select(RaidPlanner.ChoiceName).Distinct());

        if (!task.IsActive && !task.IsComplete)
        {
            AddSection(QuestDetailsBody, "Before you can start it", task.TaskRequirements
                .Select(r => r.Task.Id is not null ? _tasksById.GetValueOrDefault(r.Task.Id) : null)
                .OfType<QuestTask>()
                .Where(t => !t.IsComplete)
                .Select(t => $"Quest: {t.Name}")
                .Concat(task.TraderRequirements.Select(r => $"{r.TraderName} at loyalty level {r.Level}"))
                .Concat(task.HasHiddenRequirement ? new[] { "Something Tarkov checks but doesn't publish" } : Array.Empty<string>()));
        }

        QuestWikiButton.Visibility = task.WikiLink is not null ? Visibility.Visible : Visibility.Collapsed;
        QuestDetailsPanel.Visibility = Visibility.Visible;
    }

    private void OnQuestWikiClick(object sender, RoutedEventArgs e)
    {
        // The link comes from downloaded data and is handed to Windows to
        // open, so only accept an actual web address.
        if ((QuestGrid.SelectedItem as QuestListItem)?.Task.WikiLink is { } link &&
            Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
    }

    private void RefreshKeepList()
    {
        // With either half missing, needed items would look safe to sell.
        if (!_isLoaded || _allStations.Count == 0)
        {
            _keepList = new();
            KeepListGrid.ItemsSource = null;
            KeepListStatusText.Text = "Waiting for quest and hideout data...";
            return;
        }

        _keepList = KeepList.Build(_allTasks, _allStations, _character, onlySoon: false);

        var shown = KeepListSoonCheckBox.IsChecked == true
            ? KeepList.Build(_allTasks, _allStations, _character, onlySoon: true)
            : _keepList;
        var query = KeepListSearchBox.Text.Trim();
        var rows = shown
            .Where(e => query.Length == 0 || e.Items.Any(i => i.Name.Contains(query, StringComparison.OrdinalIgnoreCase)))
            .Select(e => new KeepListRow(e))
            .ToList();

        KeepListGrid.ItemsSource = rows;
        KeepListStatusText.Text = $"{rows.Count} items";
    }

    private void OnKeepListFilterChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
        {
            RefreshKeepList();
        }
    }

    private sealed record RaidPlanMapOption(string Label, string NormalizedName);

    private bool _isRefreshingRaidPlanMaps;

    // selectMap switches to that map (the raid being loaded); otherwise the
    // current choice is kept.
    private void RefreshRaidPlan(string? selectMap = null)
    {
        if (!_isLoaded)
        {
            return;
        }

        var questCounts = RaidPlanner.CountQuestsByMap(_allTasks);
        var options = _extractsByMap.Keys.Where(m => MapNames.BaseName(m) == m).Union(questCounts.Keys)
            .Select(m => (Name: m, Count: questCounts.GetValueOrDefault(m)))
            .OrderByDescending(m => m.Count).ThenBy(m => m.Name)
            .Select(m => new RaidPlanMapOption(
                MapNames.Display(m.Name) + m.Count switch { 0 => "", 1 => " (1 quest)", var n => $" ({n} quests)" }, m.Name))
            .ToList();

        var wanted = selectMap
            ?? (RaidPlanMapComboBox.SelectedItem as RaidPlanMapOption)?.NormalizedName
            ?? _currentMapNormalizedName;

        _isRefreshingRaidPlanMaps = true;
        RaidPlanMapComboBox.ItemsSource = options;
        RaidPlanMapComboBox.SelectedItem = options.Find(o => o.NormalizedName == wanted) ?? options.FirstOrDefault();
        _isRefreshingRaidPlanMaps = false;

        ShowRaidPlan();
    }

    private void OnRaidPlanMapChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isRefreshingRaidPlanMaps)
        {
            ShowRaidPlan();
        }
    }

    private void ShowRaidPlan()
    {
        RaidPlanQuestsPanel.Children.Clear();
        RaidPlanNeedsPanel.Children.Clear();
        if ((RaidPlanMapComboBox.SelectedItem as RaidPlanMapOption)?.NormalizedName is not { } map)
        {
            return;
        }

        var plan = RaidPlanner.Build(_allTasks, map);

        if (plan.Quests.Count == 0)
        {
            AddSection(RaidPlanQuestsPanel, "No active quests on this map", new[] { "Pick another map, or accept more quests from traders." });
        }
        foreach (var quest in plan.Quests)
        {
            AddSection(RaidPlanQuestsPanel, $"{quest.Name} ({quest.TraderName})", quest.Objectives);
        }
        foreach (var quest in plan.AnyMapQuests)
        {
            AddSection(RaidPlanQuestsPanel, $"Any map: {quest.Name} ({quest.TraderName})", quest.Objectives);
        }

        AddSection(RaidPlanNeedsPanel, "Keys to bring", plan.Keys.DefaultIfEmpty("None"));
        AddSection(RaidPlanNeedsPanel, "Items to bring", plan.ItemsToBring.DefaultIfEmpty("None"));

        if (_currentGameMode == GameMode.PvpSeason)
        {
            AddSection(RaidPlanNeedsPanel, "Extracts may differ", new[] { ExtractRow.SeasonWarning });
        }

        var extracts = _extractsByMap.GetValueOrDefault(map) ?? new();
        AddSection(RaidPlanNeedsPanel, "PMC extracts", ExtractRow.For(extracts, "pmc").Select(r => r.Label).DefaultIfEmpty("No data"));
        AddSection(RaidPlanNeedsPanel, "Scav extracts", ExtractRow.For(extracts, "scav").Select(r => r.Label).DefaultIfEmpty("No data"));
    }

    private static void AddHeading(System.Windows.Controls.Panel panel, string heading) =>
        panel.Children.Add(new TextBlock
        {
            Text = heading,
            FontWeight = FontWeights.Bold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 2),
        });

    // Adds a heading with bullet points under it, or nothing if there are none.
    private static void AddSection(System.Windows.Controls.Panel panel, string heading, IEnumerable<string> lines)
    {
        var items = lines.ToList();
        if (items.Count == 0)
        {
            return;
        }

        AddHeading(panel, heading);
        foreach (var item in items)
        {
            panel.Children.Add(new TextBlock
            {
                Text = $"•  {item}",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(6, 1, 0, 1),
            });
        }
    }
}
