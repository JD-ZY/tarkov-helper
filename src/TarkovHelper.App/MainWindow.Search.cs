using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TarkovHelper.Core;
using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

// The search box at the top, which finds anything in the app.
public partial class MainWindow
{
    private const int MaxResults = 12;

    public sealed record SearchRow(SearchEntry Entry)
    {
        public string Name => Entry.Name;
        public string Kind => Entry.Kind;

        // Items have their picture, everything else a symbol.
        public string? ItemId => (Entry.Target as ItemDetails)?.Id;
        public string Icon => Entry.Target switch
        {
            ItemDetails => string.Empty,
            QuestTask => "\uE7C1",
            HideoutStation => "\uE80F",
            ExtractPlace => "\uE805",
            BossPlace => "\uE77B",
            _ => "\uE707",
        };
    }

    private sealed record BossPlace(string Map);

    private sealed record ExtractPlace(string Map, MapExtract Extract);

    // In this order when two match equally well.
    private IEnumerable<SearchEntry> SearchEntries()
    {
        var maps = _extractsByMap.Keys.Select(MapNames.BaseName).Distinct().ToList();
        return maps.Select(m => new SearchEntry(MapNames.Display(m), null, "Map", m))
            .Concat(_mapDetails
                .SelectMany(m => m.Value.Bosses.Select(b => (b.Name, b.Chance, Map: MapNames.BaseName(m.Key))))
                .GroupBy(b => b.Name)
                .Select(g => g.MaxBy(b => b.Chance))
                .Select(b => new SearchEntry(b.Name, null, $"Boss on {MapNames.Display(b.Map)}", new BossPlace(b.Map))))
            .Concat(_allTasks.Where(t => QuestAvailability.IsForFaction(t, _character))
                .Select(t => new SearchEntry(t.Name, null, $"{(t.IsActive ? "Active quest" : t.IsComplete ? "Finished quest" : "Quest")} from {t.Trader.Name}", t)))
            .Concat(_allStations.Select(s => new SearchEntry(s.Name, null, "Hideout", s)))
            .Concat(maps.SelectMany(m => (_extractsByMap.GetValueOrDefault(m) ?? new()).DistinctBy(e => e.Name)
                .Select(e => new SearchEntry(e.Name, null, $"Extract on {MapNames.Display(m)}", new ExtractPlace(m, e)))))
            .Concat(_items.Values.Where(i => !i.Types.Contains("preset")).Select(i => new SearchEntry(i.Name, i.ShortName, "Item", i)));
    }

    private void OnFind(object sender, ExecutedRoutedEventArgs e)
    {
        TopSearchBox.Focus();
        TopSearchBox.SelectAll();
    }

    private void OnTopSearchChanged(object sender, RoutedEventArgs e)
    {
        var rows = TopSearchBox.IsKeyboardFocused
            ? QuickSearch.Find(SearchEntries(), TopSearchBox.Text, MaxResults).Select(r => new SearchRow(r)).ToList()
            : new List<SearchRow>();
        SearchResults.ItemsSource = rows;
        SearchResults.SelectedIndex = rows.Count > 0 ? 0 : -1;
        NoResultsText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SearchPopup.IsOpen = TopSearchBox.IsKeyboardFocused && TopSearchBox.Text.Trim().Length > 0;
    }

    private void OnTopSearchKeyDown(object sender, KeyEventArgs e)
    {
        var step = e.Key switch { Key.Down => 1, Key.Up => -1, _ => 0 };
        if (step != 0 && SearchResults.Items.Count > 0)
        {
            SearchResults.SelectedIndex = Math.Clamp(SearchResults.SelectedIndex + step, 0, SearchResults.Items.Count - 1);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            OpenResult(SearchResults.SelectedItem as SearchRow);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CloseSearch();
            e.Handled = true;
        }
    }

    // The rows can't take the focus, so clicking one doesn't close the list first.
    private void OnTopSearchLostFocus(object sender, RoutedEventArgs e) => SearchPopup.IsOpen = false;

    private void OnSearchResultClick(object sender, MouseButtonEventArgs e) =>
        OpenResult((sender as FrameworkElement)?.DataContext as SearchRow);

    private void CloseSearch()
    {
        TopSearchBox.Text = string.Empty;
        SearchPopup.IsOpen = false;
        Keyboard.ClearFocus();
    }

    private void OpenResult(SearchRow? row)
    {
        if (row is null)
        {
            return;
        }

        CloseSearch();
        switch (row.Entry.Target)
        {
            case ItemDetails item:
                ShowItem(item.Id);
                break;
            case QuestTask task:
                ShowQuest(task);
                break;
            case HideoutStation:
                HideoutNav.IsChecked = true;
                HideoutList.UpdateLayout();
                var found = HideoutList.Items.OfType<HideoutStationRow>().FirstOrDefault(r => r.Station == row.Entry.Target);
                (HideoutList.ItemContainerGenerator.ContainerFromItem(found) as FrameworkElement)?.BringIntoView();
                break;
            case ExtractPlace place:
                _map.ShowExtract(place.Map, place.Extract);
                ShowMap();
                break;
            case BossPlace place:
                _map.ShowBosses(place.Map);
                ShowMap();
                break;
            case string map:
                _map.PickMap(map);
                ShowMap();
                break;
        }
    }
}
