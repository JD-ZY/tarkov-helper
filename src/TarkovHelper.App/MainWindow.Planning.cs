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
        _stash = _stashRepository.Load(_currentGameMode);
        _map.SetStash(_stash);
        ModeText.Text = ModeName(_currentGameMode);
        CharacterTitle.Text = $"My {ModeName(_currentGameMode)} character";

        _isShowingCharacter = true;
        PlayerLevelBox.Text = _character.Level?.ToString() ?? string.Empty;
        FactionComboBox.SelectedIndex = _character.Faction switch { "BEAR" => 1, "USEC" => 2, _ => 0 };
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
        var side = FactionComboBox.SelectedIndex switch { 1 => "BEAR", 2 => "USEC", _ => null };
        if (side != _character.Faction)
        {
            _character.Faction = side;
            _stash.KeepAllFor(KeepList.Build(_allTasks, _allStations, _character, onlySoon: false));
            _stashRepository.Save(_stash, _currentGameMode);
        }
        _characterRepository.Save(_character, _currentGameMode);
        OnProgressChanged();
    }

    // Keep list

    private List<KeepListEntry> _keepList = new();
    private Stash _stash = new();

    // Item ID -> what it's needed for soon, without what the player has enough of.
    private Dictionary<string, string> _wantedItems = new();

    // Item ID -> what to say about it in a list.
    private Dictionary<string, string> _keepNotes = new();

    private void RebuildKeepList()
    {
        // With either half missing, needed items would look safe to sell.
        _keepList = !_isLoaded || _allStations.Count == 0
            ? new()
            : KeepList.Build(_allTasks, _allStations, _character, onlySoon: false);

        // While switching mode, one of these can still be the other character's.
        if (_keepList.Count > 0 && _allTasksMode == _currentGameMode && _allStationsMode == _currentGameMode && _stash.TakeWhatWasHandedIn(_keepList))
        {
            _stashRepository.Save(_stash, _currentGameMode);
        }

        _keepNotes = new();
        foreach (var entry in _keepList.OrderByDescending(e => e.Items.Count))
        {
            // The entry for just the one item comes last, so it wins.
            foreach (var item in entry.Items.Where(i => i.Id is not null))
            {
                _keepNotes[item.Id!] = entry.Items.Count == 1
                    ? $"Keep {entry.Count}" + (_stash.CountOf(item.Id) is > 0 and var have ? $", have {have}" : string.Empty)
                    : "Worth keeping";
            }
        }

        var wanted = new Dictionary<string, string>();
        foreach (var entry in _keepList.Count == 0 ? new() : KeepList.Build(_allTasks, _allStations, _character, onlySoon: true))
        {
            if (_stash.CountFor(entry) >= entry.Count)
            {
                continue;
            }

            // Here the entry for just the one item comes first.
            foreach (var item in entry.Items.Where(i => i.Id is not null))
            {
                wanted.TryAdd(item.Id!, string.Join(", ", entry.Quests.Concat(entry.Hideout)));
            }
        }
        _wantedItems = wanted;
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
        var howToGet = new HowToGet(_items, _trades, _allStations, _looseLoot, _character, _allTasks, _mapDetails.Values.SelectMany(m => m.Bosses));
        var query = KeepListSearchBox.Text.Trim();
        var rows = shown
            .Where(e => query.Length == 0 || e.Items.Any(i => i.Name.Contains(query, StringComparison.OrdinalIgnoreCase)))
            .Select(e => new KeepListRow(e, _stash, howToGet.Describe(e)))
            .Where(r => KeepListMissingCheckBox.IsChecked != true || !r.HasEnough)
            .ToList();

        // Keeps the order the player clicked a column into.
        var sorting = KeepListGrid.Items.SortDescriptions.ToList();
        KeepListGrid.ItemsSource = rows;
        foreach (var sort in sorting)
        {
            KeepListGrid.Items.SortDescriptions.Add(sort);
        }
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

    private void OnHaveMoreClick(object sender, RoutedEventArgs e) => ChangeHave((sender as FrameworkElement)?.DataContext, 1);

    private void OnHaveFewerClick(object sender, RoutedEventArgs e) => ChangeHave((sender as FrameworkElement)?.DataContext, -1);

    // From a row of the keep list, or for the item being looked at.
    private void ChangeHave(object? row, int change)
    {
        if ((row as KeepListRow)?.ItemId is not { } itemId)
        {
            if ((ItemList.SelectedItem as ItemRow)?.Id is not { } selected)
            {
                return;
            }

            itemId = selected;
        }

        // Some quests want thousands of rounds.
        change *= Keyboard.Modifiers switch { ModifierKeys.Shift => 10, ModifierKeys.Control => 100, _ => 1 };
        SetHave(itemId, _stash.CountOf(itemId) + change);
        RefreshPage();
    }

    private void SetHave(string itemId, int count)
    {
        _stash.Set(itemId, count, _keepList);
        _stashRepository.Save(_stash, _currentGameMode);
        _map.SetStash(_stash);
        RebuildKeepList();
    }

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

        if (_mapDetails.GetValueOrDefault(map) is { } details)
        {
            if (details.Players.Length > 0)
            {
                AddText(RaidPlanNeedsPanel, $"{MapNames.Display(map)} has {details.Players} PMCs in a raid.", "DimBrush");
            }
            AddLinks(RaidPlanNeedsPanel, "Gets you in", details.AccessItems
                .Where(_itemNames.ContainsKey)
                .Select(i => (_itemNames[i], (Action)(() => ShowItem(i)))));
        }

        AddNeeds("Keys to bring", plan.Keys);
        AddLinks(RaidPlanNeedsPanel, "Your other keys for this map", (_mapDetails.GetValueOrDefault(map)?.Locks ?? new())
            .Where(l => _stash.CountOf(l.KeyId) > 0 && !plan.Keys.Exists(k => k.Items.Exists(i => i.Id == l.KeyId)))
            .DistinctBy(l => l.KeyId)
            .OrderBy(l => l.KeyName)
            .Select(l => (l.KeyName, (Action)(() => ShowItem(l.KeyId)))));
        AddNeeds("Items to bring", plan.ItemsToBring);

        const int mostFinds = 10;
        var finds = (_looseLoot?.ItemsOn(map) ?? new())
            .Where(i => _wantedItems.ContainsKey(i.Key) && _itemNames.ContainsKey(i.Key))
            .OrderByDescending(i => i.Value).ToList();
        AddLinks(RaidPlanNeedsPanel, "You need these, and they can lie around here", finds.Take(mostFinds)
            .Select(i => ($"{_itemNames[i.Key]} ({i.Value} {(i.Value == 1 ? "spot" : "spots")})", (Action)(() => ShowSpotsOn(map, i.Key)))));
        if (finds.Count > mostFinds)
        {
            AddText(RaidPlanNeedsPanel, $"And {finds.Count - mostFinds} more, see the Loot tab of the map.", "DimBrush");
        }

        AddLinks(RaidPlanNeedsPanel, "Bosses", (_mapDetails.GetValueOrDefault(map)?.Bosses ?? new())
            .Where(b => !b.IsTriggered)
            .OrderByDescending(b => b.Chance)
            .Select(b => (
                $"{b.Name}: {Math.Round(b.Chance * 100)}%" +
                    (RaidPlanner.QuestsAbout(b, _allTasks, map) is { Count: > 0 } quests ? $" ({string.Join(", ", quests)})" : string.Empty),
                (Action)(() =>
                {
                    _map.ShowBosses(map);
                    ShowMap();
                }))));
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
        var heading = new System.Windows.Controls.Button
        {
            Content = prefix + quest.Name,
            Style = (Style)FindResource("LinkButton"),
            FontFamily = (System.Windows.Media.FontFamily)FindResource("HeadingFont"),
            FontSize = 15,
            Margin = new Thickness(0, 14, 0, 4),
        };
        heading.Click += (_, _) => ShowQuest(quest.Quest);
        RaidPlanQuestsPanel.Children.Add(heading);
        AddText(RaidPlanQuestsPanel, quest.Quest.Trader.Name, "DimBrush");
        foreach (var step in quest.Steps)
        {
            // Two pieces, so a long one's next line starts under its first.
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            row.Children.Add(new TextBlock { Text = "•", Width = 14 });
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = RaidPlanner.DescribeObjective(step), TextWrapping = TextWrapping.Wrap });
            step.Conditions.ForEach(c => AddText(text, c, "DimBrush"));
            row.Children.Add(text);
            RaidPlanQuestsPanel.Children.Add(row);
        }
    }

    private void AddNeeds(string heading, List<RaidPlanNeed> needs)
    {
        if (needs.Count == 0)
        {
            AddSection(RaidPlanNeedsPanel, heading, new[] { "None" });
        }
        AddLinks(RaidPlanNeedsPanel, heading, needs.Select(n => (
            n.Label + (!_stash.HasAny(n.Items) ? string.Empty
                : heading.StartsWith("Keys", StringComparison.Ordinal) ? ", you have it" : $", you have {n.Items.Sum(i => _stash.CountOf(i.Id))}"),
            (Action)(() => ShowItem(n.Items[0].Id)))));
    }
}
