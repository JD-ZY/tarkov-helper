using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TarkovHelper.Core;
using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

// What to do next, worked out from quests, hideout and character: the raid
// plan, the keep list and the player's own details.
public partial class MainWindow
{
    private PlayerCharacter _character = new();
    private bool _isShowingCharacter;

    // The player's character

    private void ShowCharacter()
    {
        _character = _characterRepository.Load(_currentGameMode);
        ModeText.Text = ModeName(_currentGameMode);
        CharacterTitle.Text = $"My {ModeName(_currentGameMode)} character";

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

    // Keep list

    private List<KeepListEntry> _keepList = new();

    // Item ID -> what to say about it in a list.
    private Dictionary<string, string> _keepNotes = new();

    private void RebuildKeepList()
    {
        // With either half missing, needed items would look safe to sell.
        _keepList = !_isLoaded || _allStations.Count == 0
            ? new()
            : KeepList.Build(_allTasks, _allStations, _character, onlySoon: false);

        _keepNotes = new();
        foreach (var entry in _keepList.OrderByDescending(e => e.Items.Count))
        {
            // The entry for just the one item comes last, so it wins.
            foreach (var item in entry.Items.Where(i => i.Id is not null))
            {
                _keepNotes[item.Id!] = entry.Items.Count == 1 ? $"Keep {entry.Count}" : "Worth keeping";
            }
        }

        var wanted = new Dictionary<string, string>();
        foreach (var entry in _keepList.Count == 0 ? new() : KeepList.Build(_allTasks, _allStations, _character, onlySoon: true))
        {
            // Here the entry for just the one item comes first.
            foreach (var item in entry.Items.Where(i => i.Id is not null))
            {
                wanted.TryAdd(item.Id!, string.Join(", ", entry.Quests.Concat(entry.Hideout)));
            }
        }
        _map.SetWantedItems(wanted);
    }

    private void RefreshKeepList()
    {
        if (_keepList.Count == 0)
        {
            KeepListGrid.ItemsSource = null;
            KeepListStatusText.Text = "Waiting for quests and hideout to load...";
            return;
        }

        var shown = KeepListSoonCheckBox.IsChecked == true
            ? KeepList.Build(_allTasks, _allStations, _character, onlySoon: true)
            : _keepList;
        var query = KeepListSearchBox.Text.Trim();
        var rows = shown
            .Where(e => query.Length == 0 || e.Items.Any(i => i.Name.Contains(query, StringComparison.OrdinalIgnoreCase)))
            .Select(e => new KeepListRow(e))
            .ToList();

        KeepListGrid.ItemsSource = rows;
        KeepListStatusText.Text = $"{rows.Count} {(rows.Count == 1 ? "item" : "items")}";
    }

    private void OnKeepListFilterChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
        {
            RefreshKeepList();
        }
    }

    private void OnKeepListDoubleClick(object sender, MouseButtonEventArgs e) => ShowItem(RowAt<KeepListRow>(e.OriginalSource)?.ItemId);

    // Raid plan

    private bool _isRefreshingRaidPlanMaps;

    // selectMap switches to that map (the raid being loaded); otherwise the
    // current choice is kept.
    private void RefreshRaidPlanMaps(string? selectMap = null)
    {
        if (!_isLoaded)
        {
            return;
        }

        var questCounts = RaidPlanner.CountQuestsByMap(_allTasks);
        var options = _extractsByMap.Keys.Where(m => MapNames.BaseName(m) == m).Union(questCounts.Keys)
            .Select(m => (Name: m, Count: questCounts.GetValueOrDefault(m)))
            .OrderByDescending(m => m.Count).ThenBy(m => m.Name)
            .Select(m => new MapChoice(
                MapNames.Display(m.Name) + m.Count switch { 0 => "", 1 => " (1 quest)", var n => $" ({n} quests)" }, m.Name))
            .ToList();

        var wanted = selectMap ?? (RaidPlanMapComboBox.SelectedItem as MapChoice)?.NormalizedName ?? _currentMapNormalizedName;

        _isRefreshingRaidPlanMaps = true;
        RaidPlanMapComboBox.ItemsSource = options;
        RaidPlanMapComboBox.SelectedItem = options.Find(o => o.NormalizedName == wanted) ?? options.FirstOrDefault();
        _isRefreshingRaidPlanMaps = false;
    }

    private void OnRaidPlanMapChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isRefreshingRaidPlanMaps)
        {
            ShowRaidPlan();
        }
    }

    private void OnRaidPlanOpenMapClick(object sender, RoutedEventArgs e)
    {
        if ((RaidPlanMapComboBox.SelectedItem as MapChoice)?.NormalizedName is { } map)
        {
            _map.PickMap(map);
        }
        ShowMap();
    }

    private void ShowRaidPlan()
    {
        RaidPlanQuestsPanel.Children.Clear();
        RaidPlanNeedsPanel.Children.Clear();
        if ((RaidPlanMapComboBox.SelectedItem as MapChoice)?.NormalizedName is not { } map)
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
            AddQuestPlan(quest, string.Empty);
        }
        foreach (var quest in plan.AnyMapQuests)
        {
            AddQuestPlan(quest, "Any map: ");
        }

        AddSection(RaidPlanNeedsPanel, "Keys to bring", plan.Keys.Select(k => k.Label).DefaultIfEmpty("None"));
        AddSection(RaidPlanNeedsPanel, "Items to bring", plan.ItemsToBring.Select(i => i.Label).DefaultIfEmpty("None"));

        AddSection(RaidPlanNeedsPanel, "Bosses", (_mapDetails.GetValueOrDefault(map)?.Bosses ?? new())
            .Where(b => !b.IsTriggered)
            .OrderByDescending(b => b.Chance)
            .Select(b => $"{b.Name}: {Math.Round(b.Chance * 100)}%"));
        if (_goonReport is { } goons)
        {
            AddText(RaidPlanNeedsPanel, GoonReportRepository.Describe(goons, DateTime.UtcNow), goons.Map == map ? "WarnBrush" : "DimBrush");
        }

        if (_currentGameMode == GameMode.PvpSeason)
        {
            AddHeading(RaidPlanNeedsPanel, "Extracts may be different in the season");
            AddText(RaidPlanNeedsPanel, ExtractRow.SeasonWarning, "WarnBrush");
        }

        var extracts = _extractsByMap.GetValueOrDefault(map) ?? new();
        AddSection(RaidPlanNeedsPanel, "PMC extracts", ExtractRow.For(extracts, "pmc").Select(r => r.Label).DefaultIfEmpty("No data"));
        AddSection(RaidPlanNeedsPanel, "Scav extracts", ExtractRow.For(extracts, "scav").Select(r => r.Label).DefaultIfEmpty("No data"));
    }

    private void AddQuestPlan(RaidPlanQuest quest, string prefix)
    {
        AddHeading(RaidPlanQuestsPanel, prefix + quest.Name);
        AddText(RaidPlanQuestsPanel, quest.TraderName, "DimBrush");
        foreach (var objective in quest.Objectives)
        {
            // Two pieces, so a long one's next line starts under its first.
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            row.Children.Add(new TextBlock { Text = "•", Width = 14 });
            row.Children.Add(new TextBlock { Text = objective, TextWrapping = TextWrapping.Wrap });
            RaidPlanQuestsPanel.Children.Add(row);
        }
    }
}
