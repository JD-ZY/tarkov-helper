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

        HideoutStatusText.Text = $"Your {ModeName(_allStationsMode)} hideout: {_allStations.Sum(s => s.CurrentLevel)} of {_allStations.Sum(s => s.Levels.Count)} levels built. " +
            "Set each station's level with + and -. Tarkov doesn't record them where this app can read them.";
        HideoutList.ItemsSource = _allStations.OrderBy(s => s.Name).Select(s => new HideoutStationRow(s, _trades)).ToList();
    }

    private void OnHideoutUpClick(object sender, RoutedEventArgs e) => ChangeHideoutLevel(sender, 1);

    private void OnHideoutDownClick(object sender, RoutedEventArgs e) => ChangeHideoutLevel(sender, -1);

    private void ChangeHideoutLevel(object sender, int change)
    {
        if ((sender as FrameworkElement)?.DataContext is not HideoutStationRow row)
        {
            return;
        }

        var before = row.CurrentLevel;
        row.CurrentLevel += change;
        if (row.CurrentLevel == before)
        {
            return;
        }

        _hideoutRepository.SetStationLevel(row.Station.Id, row.CurrentLevel, _allStationsMode);
        RebuildKeepList();
        HideoutStatusText.Text = $"{row.Name} set to level {row.CurrentLevel}. The keep list has been updated.";
    }
}
