using System.Windows;
using System.Windows.Threading;
using OpenCvSharp;
using TarkovHelper.Core;

namespace TarkovHelper.App;

// Works out which extracts the player has this raid, from the list the game
// shows when a raid starts and on a double-tap of O. tarkov.dev only knows
// every extract there is, and the logs don't say which are given out.
public partial class MainWindow
{
    private readonly RaidExtractList _raidExtracts = new();
    private readonly DispatcherTimer _extractListTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private ExtractListReader? _extractListReader;
    private bool _isReadingExtractList;
    private string? _raidExtractsMap;

    // Goes up with every raid, so a reading that finishes late isn't used for the next.
    private int _extractListRaid;

    private void StartExtractList()
    {
        _extractListReader = new ExtractListReader(TessdataPath);
        ExtractListCheckBox.IsChecked = _settings.ReadExtractList;
        _extractListTimer.Tick += async (_, _) => await CheckForExtractListAsync();
        _extractListTimer.IsEnabled = _settings.ReadExtractList;
        Closed += (_, _) =>
        {
            _extractListTimer.Stop();
            _extractListReader.Dispose();
        };
    }

    private void OnReadExtractListChanged(object sender, RoutedEventArgs e)
    {
        var isOn = ExtractListCheckBox.IsChecked == true;
        _settings.SetReadExtractList(isOn);
        _extractListTimer.IsEnabled = isOn && _extractListReader is not null;
        if (!isOn)
        {
            ForgetRaidExtracts();
        }
    }

    private async Task CheckForExtractListAsync()
    {
        // The map is unknown if this app was opened partway through a raid,
        // unless the player has picked it by hand.
        var map = _currentMapNormalizedName ?? _displayedMapNormalizedName;
        if (_isReadingExtractList || _screenCapture is not { } capture || _extractListReader is not { } reader ||
            map is null || !_extractsByMap.TryGetValue(map, out var mapExtracts) || FindGameInFront() is not { } window)
        {
            return;
        }

        _isReadingExtractList = true;
        var raid = _extractListRaid;
        try
        {
            var rows = await Task.Run(() =>
            {
                using var header = capture.CaptureTopRight(window, ExtractListReader.HeaderSize);
                if (header is null || !ExtractListReader.IsListShowing(header))
                {
                    return null;
                }

                using var panel = capture.CaptureTopRight(window, ExtractListReader.PanelSize);
                return panel is null ? null : reader.Read(panel);
            });

            if (raid != _extractListRaid)
            {
                return;
            }

            if (rows is null)
            {
                _raidExtracts.OnClosed();
                return;
            }

            _raidExtracts.Add(rows, mapExtracts);
            _raidExtractsMap = map;
            _mapWindow?.SetRaidExtracts(map, _raidExtracts);
        }
        catch (Exception)
        {
            // Tried again in a second. Without it the map shows every extract.
        }
        finally
        {
            _isReadingExtractList = false;
        }
    }

    private void ForgetRaidExtracts()
    {
        _extractListRaid++;
        _raidExtracts.Clear();
        _raidExtractsMap = null;
        _mapWindow?.SetRaidExtracts(null, _raidExtracts);
    }
}
