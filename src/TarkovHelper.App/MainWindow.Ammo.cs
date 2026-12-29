using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using TarkovHelper.Core;

namespace TarkovHelper.App;

// The ammo page.
public partial class MainWindow
{
    private const string AnyCaliber = "Every calibre";
    private List<AmmoRow> _allAmmoRows = new();
    private bool _isFillingCalibers;

    private async Task LoadAmmoAsync(bool forceRefresh)
    {
        AmmoStatusText.Text = "Loading...";
        try
        {
            var mode = _currentGameMode;
            var ammo = await _ammoRepository.LoadAmmoAsync(mode, forceRefresh);
            if (mode != _currentGameMode)
            {
                return;
            }

            _allAmmoRows = ammo
                .Select(a => new AmmoRow(a))
                .OrderBy(r => r.Caliber)
                .ThenByDescending(r => r.PenetrationPower)
                .ToList();

            _isFillingCalibers = true;
            var picked = AmmoCaliberComboBox.SelectedItem as string;
            var calibers = _allAmmoRows.Select(r => r.Caliber).Distinct().Prepend(AnyCaliber).ToList();
            AmmoCaliberComboBox.ItemsSource = calibers;
            AmmoCaliberComboBox.SelectedItem = picked is not null && calibers.Contains(picked) ? picked : AnyCaliber;
            _isFillingCalibers = false;
            RefreshPage();
        }
        catch (Exception ex)
        {
            AppLog.Write("Loading ammo", ex);
            AmmoStatusText.Text = "Couldn't load the ammo.";
        }
    }

    private void OnAmmoFilterChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded && !_isFillingCalibers)
        {
            RefreshAmmo();
        }
    }

    private void RefreshAmmo()
    {
        var query = AmmoSearchBox.Text.Trim();
        var caliber = AmmoCaliberComboBox.SelectedItem as string;
        var buyableOnly = AmmoBuyableCheckBox.IsChecked == true;
        var completedQuests = _allTasks.Where(t => t.IsComplete).Select(t => t.Name).ToHashSet();
        var rows = _allAmmoRows
            .Where(r => (query.Length == 0 || r.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || r.Caliber.Contains(query, StringComparison.OrdinalIgnoreCase)) &&
                (caliber is null or AnyCaliber || r.Caliber == caliber) &&
                (!buyableOnly || AmmoGuide.CanBuy(r.AmmoData, _character.TraderLevel, completedQuests)))
            .ToList();

        // Keeps the order the player clicked a column into.
        var sorting = AmmoGrid.Items.SortDescriptions.ToList();
        var view = CollectionViewSource.GetDefaultView(rows);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(AmmoRow.Caliber)));
        AmmoGrid.ItemsSource = view;
        foreach (var sort in sorting)
        {
            view.SortDescriptions.Add(new SortDescription(sort.PropertyName, sort.Direction));
        }
        AmmoStatusText.Text = $"{rows.Count} rounds";
    }
}
