using System.Windows;
using TarkovHelper.Core;
using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

// The traders page: the player's loyalty levels, which decide what they can
// buy and which quests they can start. Tarkov doesn't record them where this
// app can read them.
public partial class MainWindow
{
    private List<TraderInfo> _traders = new();

    private async Task LoadTradersAsync(bool forceRefresh)
    {
        try
        {
            var mode = _currentGameMode;
            var traders = await _traderRepository.LoadAsync(mode, forceRefresh);
            if (mode == _currentGameMode)
            {
                _traders = traders;
                RefreshPage();
            }
        }
        catch (Exception ex)
        {
            AppLog.Write("Loading the traders", ex);
            TradersHintText.Text = "Couldn't load the traders. Check your internet connection, then press Refresh game data in Settings.";
        }
    }

    private void RefreshTraders()
    {
        if (_traders.Count == 0)
        {
            return;
        }

        TradersHintText.Text = $"Set your {ModeName(_currentGameMode)} loyalty level with each trader. It's used for which quests you can start and which ammo you can buy.";
        TraderList.ItemsSource = _traders
            .Select(t => new TraderRow(
                t, _character,
                _allTasks.Where(q => q.Trader.Name == t.Name && QuestAvailability.IsForFaction(q, _character)).ToList(),
                _allAmmoRows.Select(r => r.AmmoData), _trades))
            .ToList();
    }

    private void OnTraderUpClick(object sender, RoutedEventArgs e) => ChangeTraderLevel(sender, 1);

    private void OnTraderDownClick(object sender, RoutedEventArgs e) => ChangeTraderLevel(sender, -1);

    private void ChangeTraderLevel(object sender, int change)
    {
        if ((sender as FrameworkElement)?.DataContext is TraderRow row && row.Level + change >= 1 && row.Level + change <= row.MaxLevel)
        {
            _character.TraderLevels[row.Name] = row.Level + change;
            _characterRepository.Save(_character, _currentGameMode);
            OnProgressChanged();
        }
    }

    private void OnTraderQuestsClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not TraderRow row)
        {
            return;
        }

        QuestsNav.IsChecked = true;
        SearchBox.Text = string.Empty;
        AllQuestsButton.IsChecked = true;
        QuestMapComboBox.SelectedIndex = 0;
        QuestTraderComboBox.SelectedItem = row.Name;
    }

    private void OnSetTraderLevelsClick(object sender, RoutedEventArgs e) => TradersNav.IsChecked = true;
}
