using System.Windows;
using System.Windows.Input;
using TarkovHelper.Core;
using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

// The keys page.
public partial class MainWindow
{
    // By tarkov.dev's variant names ("night-factory").
    private Dictionary<string, MapDetails> _mapDetails = new();
    private bool _isFillingKeyMaps;

    private async Task LoadMapDetailsAsync(bool forceRefresh)
    {
        try
        {
            var mode = _currentGameMode;
            var details = await _mapDetailsRepository.LoadAsync(mode, forceRefresh);
            if (mode != _currentGameMode)
            {
                return;
            }

            _mapDetails = details;
            FillKeyMaps();
            RefreshPage();
        }
        catch (Exception ex)
        {
            AppLog.Write("Loading doors and bosses", ex);
            KeyStatusText.Text = "Couldn't load which doors there are.";
        }
    }

    private void FillKeyMaps()
    {
        _isFillingKeyMaps = true;
        var picked = (KeyMapComboBox.SelectedItem as MapChoice)?.NormalizedName;
        var maps = _mapDetails.Where(m => m.Value.Locks.Count > 0)
            .Select(m => MapNames.BaseName(m.Key)).Distinct().Order()
            .Select(m => new MapChoice(MapNames.Display(m), m))
            .Prepend(new MapChoice("Every map", null))
            .ToList();
        KeyMapComboBox.ItemsSource = maps;
        KeyMapComboBox.SelectedItem = maps.Find(m => m.NormalizedName == picked) ?? maps[0];
        _isFillingKeyMaps = false;
    }

    private void OnKeyFilterChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded && !_isFillingKeyMaps)
        {
            RefreshKeys();
        }
    }

    private void RefreshKeys()
    {
        var query = KeySearchBox.Text.Trim();
        var map = (KeyMapComboBox.SelectedItem as MapChoice)?.NormalizedName;
        var rows = KeyGuide.Build(_mapDetails, _allTasks, _items, _character)
            .Where(k => (query.Length == 0 || k.Name.Contains(query, StringComparison.OrdinalIgnoreCase)) &&
                (map is null || k.Doors.ContainsKey(map)) &&
                (KeyQuestsCheckBox.IsChecked != true || k.Quests.Count > 0) &&
                (KeyOwnedCheckBox.IsChecked != true || _stash.CountOf(k.Id) > 0))
            .OrderByDescending(k => k.IsNeededForActiveQuest)
            .ThenBy(k => k.Name, StringComparer.OrdinalIgnoreCase)
            .Select(k => new KeyRow(k, _stash.CountOf(k.Id) > 0))
            .ToList();
        KeyGrid.ItemsSource = rows;
        KeyStatusText.Text = _mapDetails.Count == 0 ? "Loading..." : $"{rows.Count} keys";
    }

    // The list stays as it is, so the row doesn't jump away from the mouse.
    private void OnKeyOwnedClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is KeyRow row)
        {
            SetHave(row.Id, row.IsOwned ? 1 : 0);
        }
    }

    private void OnKeyDoubleClick(object sender, MouseButtonEventArgs e) => ShowItem(RowAt<KeyRow>(e.OriginalSource)?.Id);

    private void OnKeyMapClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string map)
        {
            ShowDoorsOn(map);
        }
    }

    private void ShowDoorsOn(string map)
    {
        _map.ShowLocks();
        _map.PickMap(map);
        ShowMap();
    }
}
