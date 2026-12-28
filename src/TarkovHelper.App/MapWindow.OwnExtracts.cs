using System.Windows;
using TarkovHelper.Core;
using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

// The extracts the player has been given this raid, in place of every one
// there is on the map.
public partial class MapWindow
{
    private string? _ownExtractsMap;
    private List<RaidExtract> _ownExtracts = new();
    private List<string> _unknownExtracts = new();
    private HashSet<MapExtract> _uncertainExtracts = new();
    private bool _isSeason;

    // map is null when there's no raid.
    public void SetRaidExtracts(string? map, RaidExtractList list)
    {
        _ownExtractsMap = map;
        _ownExtracts = list.Extracts;
        _unknownExtracts = list.Unknown;
        UpdateCurrentExtracts();
        MapCanvas.InvalidateVisual();
    }

    private void OnOwnExtractsClick(object sender, RoutedEventArgs e)
    {
        UpdateCurrentExtracts();
        MapCanvas.InvalidateVisual();
    }

    // The player's own extracts if those are what to show, otherwise null.
    private List<RaidExtract>? UpdateOwnExtracts()
    {
        var areKnown = _ownExtracts.Count > 0 && _ownExtractsMap == _currentMapName;
        var own = areKnown && OwnExtractsCheckBox.IsChecked == true ? _ownExtracts : null;

        OwnExtractsCheckBox.Visibility = areKnown ? Visibility.Visible : Visibility.Collapsed;
        ExtractFactionComboBox.Visibility = own is null ? Visibility.Visible : Visibility.Collapsed;
        SeasonWarningText.Visibility = _isSeason && own is null ? Visibility.Visible : Visibility.Collapsed;
        _uncertainExtracts = own?.Where(e => e.IsUncertain).Select(e => e.Extract).ToHashSet() ?? new();
        return own;
    }

    private string DescribeOwnExtracts(bool isPositionKnown) =>
        (isPositionKnown ? "From your list in game, nearest first." : "From your list in game. Take a screenshot to see how far away each one is.") +
        (_unknownExtracts.Count > 0 ? $" Also on it, but couldn't be found on this map: {string.Join(", ", _unknownExtracts)}." : string.Empty);
}
