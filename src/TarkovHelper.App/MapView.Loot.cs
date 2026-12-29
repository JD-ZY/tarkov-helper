using System.Windows;
using System.Windows.Controls;
using TarkovHelper.Core;
using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;
using TarkovHelper.Core.Position;

namespace TarkovHelper.App;

// Where items can lie around on the map: one the player picked, or all the
// ones they need.
public partial class MapView
{
    private sealed record LootRow(string Id, string Name, string Note, string Spots);

    private LooseLoot _looseLoot = new();
    private IReadOnlyDictionary<string, string> _itemNames = new Dictionary<string, string>();

    // Item ID -> what it's for: active quests, ones that can be started and
    // the next hideout upgrades.
    private IReadOnlyDictionary<string, string> _wantedItems = new Dictionary<string, string>();

    private string? _shownItemId;
    private bool _isFillingLoot;

    public void SetLooseLoot(LooseLoot loot)
    {
        _looseLoot = loot;
        UpdateLoot();
        UpdateMarkers();
    }

    public void SetItemNames(IReadOnlyDictionary<string, string> names)
    {
        _itemNames = names;
        UpdateLoot();
        UpdateMarkers();
    }

    public void SetWantedItems(IReadOnlyDictionary<string, string> wanted)
    {
        _wantedItems = wanted;
        UpdateLoot();
        UpdateMarkers();
    }

    // Null shows none again.
    public void ShowItem(string? itemId)
    {
        _shownItemId = itemId;
        UpdateLoot();
        UpdateMarkers();
    }

    private void UpdateLoot()
    {
        var query = LootSearchBox.Text.Trim();
        var here = ShownDetailsName is null ? new() : _looseLoot.ItemsOn(ShownDetailsName);
        var rows = here
            .Where(i => _itemNames.ContainsKey(i.Key) &&
                (query.Length == 0 ? _wantedItems.ContainsKey(i.Key) : _itemNames[i.Key].Contains(query, StringComparison.OrdinalIgnoreCase)))
            .Select(i => new LootRow(i.Key, _itemNames[i.Key], _wantedItems.GetValueOrDefault(i.Key) ?? string.Empty, i.Value == 1 ? "1 spot" : $"{i.Value} spots"))
            .OrderByDescending(r => r.Note.Length > 0).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        _isFillingLoot = true;
        LootList.ItemsSource = rows;
        LootList.SelectedItem = rows.Find(r => r.Id == _shownItemId);
        _isFillingLoot = false;

        LootStatusText.Text = _currentMapName is null ? "Pick a map to see what can be found there."
            : here.Count == 0 ? $"Nothing is known about loose items on {MapNames.Display(_currentMapName)}."
            : rows.Count == 0 && query.Length > 0 ? "Not known to lie around on this map. It may still turn up in containers."
            : rows.Count == 0 ? "Nothing you need right now lies around on this map. Search for anything else."
            : query.Length == 0 ? "What your quests and next hideout upgrades need. Pick one to see where it can be."
            : "Pick one to see where it can be.";

        ShownItemPanel.Visibility = _shownItemId is null ? Visibility.Collapsed : Visibility.Visible;
        if (_shownItemId is { } shown)
        {
            var spots = here.GetValueOrDefault(shown);
            var nearest = PositionOnShownMap is { } position && spots > 0
                ? RelativePosition.Of(_looseLoot.SpotsFor(new HashSet<string> { shown }, ShownDetailsName!).MinBy(s => PmcSpawns.Distance(s, ToPoint(position)))!, position).Text
                : null;
            ShownItemText.Text = $"{_itemNames.GetValueOrDefault(shown) ?? "Item"}: {spots switch { 0 => "not on this map", 1 => "1 spot", _ => $"{spots} spots" }}" +
                (nearest is not null ? $", nearest {nearest}" : string.Empty);
        }
    }

    private void OnLootSearchChanged(object sender, TextChangedEventArgs e) => UpdateLoot();

    private void OnLootSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!_isFillingLoot && LootList.SelectedItem is LootRow row)
        {
            ShowItem(row.Id);
        }
    }

    private void OnHideItemClick(object sender, RoutedEventArgs e) => ShowItem(null);

    private IEnumerable<MapMarker> LootMarkers()
    {
        if (ShownDetailsName is null)
        {
            return Array.Empty<MapMarker>();
        }

        var wanted = _shownItemId is { } shown ? new[] { shown }
            : _display.ShowWantedItems ? _wantedItems.Keys.ToArray()
            : Array.Empty<string>();
        return _looseLoot.SpotsFor(wanted.ToHashSet(), ShownDetailsName).Select(spot =>
        {
            var here = wanted.Where(spot.ItemIds.Contains).ToList();
            var others = spot.ItemIds.Count - here.Count;
            return Marker(
                MarkerKind.Item, spot, string.Join(", ", here.Select(id => _itemNames.GetValueOrDefault(id) ?? "Item")), MapScene.ItemColor,
                others == 0 ? "Can be here" : $"Can be here, or one of {others} other {(others == 1 ? "thing" : "things")}");
        });
    }
}
