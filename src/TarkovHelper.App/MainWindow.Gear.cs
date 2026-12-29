using System.Windows;
using System.Windows.Input;
using TarkovHelper.Core;

namespace TarkovHelper.App;

// The gear page: weapons, armour, bags, medicine and so on side by side.
public partial class MainWindow
{
    private static readonly (GearKind Kind, string Name, string[] Columns)[] GearKinds =
    {
        (GearKind.Weapon, "Weapons", new[] { "Type", "Calibre", "Fires", "Ergonomics", "Recoil", "Weight" }),
        (GearKind.BodyArmor, "Body armour", new[] { "Class", "Durability", "Covers", "Weight", "Speed", "Turning", "Handling" }),
        (GearKind.ArmoredRig, "Armoured rigs", new[] { "Class", "Durability", "Covers", "Holds", "Weight", "Speed", "Turning", "Handling" }),
        (GearKind.Rig, "Rigs", new[] { "Holds", "Size", "Weight", "Speed", "Handling" }),
        (GearKind.Helmet, "Helmets and masks", new[] { "Class", "Durability", "Covers", "Headsets", "Weight", "Turning", "Handling" }),
        (GearKind.Plate, "Armour plates", new[] { "Class", "Durability", "Goes in", "Material", "Weight", "Speed", "Turning", "Handling" }),
        (GearKind.Backpack, "Backpacks", new[] { "Holds", "Size", "Weight", "Speed", "Turning", "Handling" }),
        (GearKind.Headset, "Headsets", new[] { "Hearing", "Distortion", "Weight" }),
        (GearKind.Medical, "Medical", new[] { "What it does", "Size" }),
        (GearKind.Stim, "Stimulants", new[] { "What it does" }),
        (GearKind.Food, "Food and drink", new[] { "What it does", "Size", "Weight" }),
        (GearKind.Grenade, "Grenades", new[] { "What it does", "Weight" }),
        (GearKind.Case, "Cases", new[] { "Holds", "Size", "Saves" }),
    };

    private static readonly string[] AlwaysShownGearColumns = { "Name", "Get it from" };

    private void OnGearFilterChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
        {
            RefreshGear();
        }
    }

    private void OnGearKindChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        // It may have been sorted by a column this kind doesn't have.
        GearGrid.Items.SortDescriptions.Clear();
        foreach (var column in GearGrid.Columns)
        {
            column.SortDirection = null;
        }
        RefreshGear();
    }

    private void RefreshGear()
    {
        if (_items.Count == 0)
        {
            return;
        }

        var (kind, _, columns) = GearKinds[Math.Max(0, GearKindComboBox.SelectedIndex)];
        foreach (var column in GearGrid.Columns.Where(c => c.Header is string))
        {
            column.Visibility = columns.Concat(AlwaysShownGearColumns).Contains((string)column.Header) ? Visibility.Visible : Visibility.Collapsed;
        }

        var query = GearSearchBox.Text.Trim();
        var completedQuests = _allTasks.Where(t => t.IsComplete).Select(t => t.Name).ToHashSet();
        var trades = _trades.ToLookup(t => t.Gives.ItemId);
        var rows = _items.Values
            .Where(i => i.Gear?.Kind == kind)
            .Select(i => new GearRow(
                i, i.Gear!.CompleteId is { } id ? _items.GetValueOrDefault(id, i) : i,
                trades[i.Gear.CompleteId ?? i.Id], _character, completedQuests))
            .Where(r => (query.Length == 0 || Has(r.Name) || Has(r.Item.ShortName) || Has(r.Caliber) || Has(r.Gear.WeaponType ?? string.Empty) || (columns.Contains("What it does") && Has(r.Does))) &&
                (GearBuyableCheckBox.IsChecked != true || r.IsForSale))
            .OrderByDescending(r => r.Gear.ArmorClass)
            .ThenByDescending(r => kind is GearKind.Rig or GearKind.Backpack or GearKind.Case ? r.Gear.Capacity : 0)
            .ThenByDescending(r => r.Gear.Hearing)
            .ThenBy(r => r.Gear.WeaponType)
            .ThenByDescending(r => r.Gear.Durability)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Keeps the order the player clicked a column into.
        var sorting = GearGrid.Items.SortDescriptions.ToList();
        GearGrid.ItemsSource = rows;
        foreach (var sort in sorting)
        {
            GearGrid.Items.SortDescriptions.Add(sort);
        }
        GearStatusText.Text = $"{rows.Count} {(rows.Count == 1 ? "item" : "items")}";

        bool Has(string text) => text.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private void OnGearDoubleClick(object sender, MouseButtonEventArgs e) => ShowItem(RowAt<GearRow>(e.OriginalSource)?.Item.Id);
}
