using System.Windows;
using TarkovHelper.Core;
using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

// The hideout page.
public partial class MainWindow
{
    private List<HideoutStation> _allStations = new();

    // Which character _allStations' levels belong to.
    private GameMode _allStationsMode = GameMode.Regular;

    private async Task LoadHideoutAsync(bool forceRefresh)
    {
        HideoutStatusText.Text = "Loading...";
        try
        {
            var mode = _currentGameMode;
            var stations = await _hideoutRepository.LoadStationsAsync(mode, forceRefresh);

            // The player switched mode while this was loading - see LoadTasksAsync.
            if (mode != _currentGameMode)
            {
                return;
            }

            _allStations = stations;
            _allStationsMode = mode;
            OnProgressChanged();
        }
        catch (Exception ex)
        {
            AppLog.Write("Loading the hideout", ex);
            HideoutStatusText.Text = "Couldn't load the hideout. Check your internet connection, then press Refresh game data in Settings.";
        }
    }

    private void RefreshHideout()
    {
        if (_allStations.Count == 0)
        {
            return;
        }

        // The ones that can be built come first, but otherwise nothing moves
        // around while the player is setting levels.
        var rows = _allStations
            .Select(s => new HideoutStationRow(s, _allStations, _trades, _character, _stash))
            .OrderByDescending(r => r.State == HideoutState.Ready)
            .ThenBy(r => r.Name)
            .ToList();
        var ready = rows.Count(r => r.State == HideoutState.Ready);
        HideoutStatusText.Text = $"Your {ModeName(_allStationsMode)} hideout: {_allStations.Sum(s => s.CurrentLevel)} of {_allStations.Sum(s => s.Levels.Count)} levels built" +
            (ready > 0 ? $", {ready} ready to build" : string.Empty) + ". " +
            "Set each station's level with + and -. Tarkov doesn't record them where this app can read them. Items turn green once you've counted enough of them.";
        HideoutList.ItemsSource = rows;
    }

    private void OnHideoutItemClick(object sender, RoutedEventArgs e) =>
        ShowItem(((sender as FrameworkElement)?.DataContext as HideoutStationRow.NeededItem)?.ItemId);

    private void OnHideoutUpClick(object sender, RoutedEventArgs e) => ChangeHideoutLevel(sender, 1);

    private void OnHideoutDownClick(object sender, RoutedEventArgs e) => ChangeHideoutLevel(sender, -1);

    private void ChangeHideoutLevel(object sender, int change)
    {
        if ((sender as FrameworkElement)?.DataContext is not HideoutStationRow row)
        {
            return;
        }

        var level = Math.Clamp(row.CurrentLevel + change, 0, row.MaxLevel);
        if (level == row.CurrentLevel)
        {
            return;
        }

        row.Station.CurrentLevel = level;
        _hideoutRepository.SetStationLevel(row.Station.Id, level, _allStationsMode);
        RebuildKeepList();
        RefreshHideout();
    }
}
