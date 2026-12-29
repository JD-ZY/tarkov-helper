using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using TarkovHelper.Core;
using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;
using TarkovHelper.Core.Position;

namespace TarkovHelper.App;

// The raid being played: where the player is, which extracts they have, and
// which bosses and spawns the map has.
public partial class MapView
{
    private sealed record BossRow(string Name, double Percent, string Chance, string Stats, string Note, string? Picture, string Quests);

    // Where someone started stops mattering once they've had time to move.
    private static readonly TimeSpan SpawnsMatterFor = TimeSpan.FromMinutes(5);

    // Hides the PMC spawns again a few minutes into the raid.
    private readonly DispatcherTimer _raidTimer = new() { Interval = TimeSpan.FromSeconds(5) };

    private Dictionary<string, MapDetails>? _mapDetails;
    private GameMode _gameMode;

    // The map being played, by its variant name ("night-factory"), or null if
    // the game hasn't loaded one since this app started.
    private string? _raidMapName;
    private CurrentRaid? _currentRaid;

    // Every place the player has been seen this raid.
    private readonly List<PlayerPosition> _trail = new();
    private bool _areSpawnsShownForRaid;
    private GoonReport? _goonReport;

    private MapExtract? _highlightedExtract;
    private List<ExtractRow> _currentExtracts = new();
    private string? _ownExtractsMap;
    private List<RaidExtract> _ownExtracts = new();
    private List<string> _unknownExtracts = new();

    private void SetUpRaidInfo()
    {
        SeasonWarningText.Text = ExtractRow.SeasonWarning;
        _raidTimer.Tick += (_, _) => ShowSpawnsForRaid(AreSpawnsFresh);
        UpdateCurrentExtracts();
    }

    private bool IsSeason => _gameMode == GameMode.PvpSeason;

    public void SetGameMode(GameMode mode)
    {
        _gameMode = mode;
        _mortarsCheckBox.Visibility = _padlocksCheckBox.Visibility = IsSeason ? Visibility.Visible : Visibility.Collapsed;
        UpdateCurrentExtracts();
        _ = LoadExtractsAsync(mode);
        _ = LoadMapDetailsAsync(mode);
    }

    private async Task LoadMapDetailsAsync(GameMode mode)
    {
        Dictionary<string, MapDetails>? details = null;
        try
        {
            details = await _mapDetailsRepository.LoadAsync(mode);
        }
        catch (Exception ex)
        {
            // Like extracts and loot, the map is still useful without these.
            AppLog.Write("Loading bosses and dangers", ex);
        }

        // The player may have switched mode while this was loading.
        if (mode == _gameMode)
        {
            _mapDetails = details;
            UpdateBosses();
            UpdateSpawns();
            UpdateMarkers();
        }
    }

    // raid is null outside a raid.
    public void SetRaid(string? mapVariantName, CurrentRaid? raid)
    {
        // Show what this player can use: a Scav can't take PMC extracts.
        if (raid is not null && raid != _currentRaid)
        {
            (raid.IsScav ? ScavExtractsButton : PmcExtractsButton).IsChecked = true;
        }

        var isNewMap = mapVariantName is not null && mapVariantName != _raidMapName;
        _raidMapName = mapVariantName;
        _currentRaid = raid;
        _raidTimer.IsEnabled = raid is not null;
        if (isNewMap)
        {
            _isManualMapOverride = false;
        }
        if (!_isManualMapOverride && RaidMapName is { } map)
        {
            _ = ShowMapAsync(map);
        }

        ShowSpawnsForRaid(AreSpawnsFresh);
        UpdateCurrentExtracts();
    }

    // The last screenshot of one raid says nothing about the next.
    public void ForgetPosition()
    {
        _lastPosition = null;
        _trail.Clear();
        SetPin(null);
        UpdateTrail();
        UpdateCurrentExtracts();
    }

    public void UpdatePosition(PlayerPosition position)
    {
        _lastPosition = position;
        _trail.Add(position);
        UpdateTrail();
        UpdateCurrentExtracts();
        if (PositionOnShownMap is not null && CurrentCalibration is { } calibration)
        {
            // Set first, so the button being ticked doesn't count as a click.
            var floor = MapCoordinateTransform.SelectLayer(position.X, position.Y, position.Z, calibration);
            if (floor != _floor)
            {
                _floor = floor;
                _ = LoadPictureAsync();
            }
        }
        CenterOnPlayer();
        Redraw();
    }

    private string? RaidMapName => _raidMapName is null ? null : MapNames.BaseName(_raidMapName);

    // Null if another map is being looked at. When the raid's map isn't known
    // (this app was opened partway through it), the player picks it by hand.
    private PlayerPosition? PositionOnShownMap => IsShowingAnotherMap ? null : _lastPosition;

    private bool IsShowingAnotherMap => _raidMapName is not null && RaidMapName != _currentMapName;

    // Which map's details go with the one on screen: the raid's own variant if
    // that's what is shown.
    private string? ShownDetailsName => _raidMapName is not null && !IsShowingAnotherMap ? _raidMapName : _currentMapName;

    private MapDetails? ShownDetails => ShownDetailsName is { } name ? _mapDetails?.GetValueOrDefault(name) : null;

    private static MapPoint ToPoint(PlayerPosition position) => new() { X = position.X, Y = position.Y, Z = position.Z };

    private static string DescribeFrom(PlayerPosition player, MapPoint place) => RelativePosition.Of(place.X, place.Z, player).Text;

    private static string DescribeFrom(PlayerPosition player, ObjectivePlace place) =>
        place.Contains(player) ? "You're in the right place" : RelativePosition.Of(place.NearestTo(player), player).Text;

    // Extracts

    // map is null when there's no raid.
    public void SetRaidExtracts(string? map, RaidExtractList list)
    {
        _ownExtractsMap = map;
        _ownExtracts = list.Extracts;
        _unknownExtracts = list.Unknown;
        UpdateCurrentExtracts();
    }

    private string? SelectedExtractFaction =>
        PmcExtractsButton.IsChecked == true ? "pmc" : ScavExtractsButton.IsChecked == true ? "scav" : null;

    // Shows the current map's extracts for the chosen faction, or the
    // player's own if those are known, both in the list and on the map.
    private void UpdateCurrentExtracts()
    {
        var areOwnKnown = _ownExtracts.Count > 0 && _ownExtractsMap == _currentMapName;
        var isOwn = areOwnKnown && OwnExtractsCheckBox.IsChecked == true;
        OwnExtractsCheckBox.Visibility = areOwnKnown ? Visibility.Visible : Visibility.Collapsed;
        FactionPanel.Visibility = isOwn ? Visibility.Collapsed : Visibility.Visible;
        SeasonWarningText.Visibility = _gameMode == GameMode.PvpSeason && !isOwn ? Visibility.Visible : Visibility.Collapsed;

        var position = PositionOnShownMap;
        var onMap = _currentMapName is not null ? _extractsByMap?.GetValueOrDefault(_currentMapName) : null;
        _currentExtracts = isOwn ? ExtractRow.For(_ownExtracts, position) : ExtractRow.For(onMap ?? new(), SelectedExtractFaction, position);

        var highlighted = _highlightedExtract;
        ExtractList.ItemsSource = _currentExtracts;
        ExtractList.SelectedItem = _currentExtracts.Find(r => r.Extract == highlighted);
        _highlightedExtract = (ExtractList.SelectedItem as ExtractRow)?.Extract;
        ExtractListStatusText.Text = _currentMapName is null ? "Pick a map to see its extracts."
            : _extractsByMap is not null && _currentExtracts.Count == 0 ? "No extracts known for this map."
            : isOwn ? DescribeOwnExtracts(position is not null)
            : position is not null ? "Nearest first, from your last screenshot. Not all are open to you: double-tap O in game to check."
            : _currentExtracts.Count > 0 && !IsShowingAnotherMap ? "Take a screenshot in game to see how far away each one is."
            : string.Empty;
        ExtractListStatusText.Visibility = ExtractListStatusText.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

        UpdateBosses();
        UpdateSpawns();
        UpdateQuests();
        UpdateLoot();
        UpdateMarkers();
    }

    private string DescribeOwnExtracts(bool isPositionKnown) =>
        (isPositionKnown ? "From your list in game, nearest first." : "From your list in game. Take a screenshot to see how far away each one is.") +
        (_unknownExtracts.Count > 0 ? $" Also on it, but couldn't be found on this map: {string.Join(", ", _unknownExtracts)}." : string.Empty);

    // The one to head for, for the small map on top of the game.
    public ExtractRow? NearestExtract =>
        PositionOnShownMap is null ? null : _currentExtracts.Find(e => !e.IsUncertain) ?? _currentExtracts.FirstOrDefault();

    // Whether the map shown is where the player is.
    public bool IsShowingPlayer => Scene.Picture is not null && PositionOnShownMap is not null;

    private void OnExtractFactionChanged(object sender, RoutedEventArgs e)
    {
        // Also raised while the view is being built.
        if (AllExtractsButton is not null && ExtractList is not null && IsInitialized)
        {
            UpdateCurrentExtracts();
        }
    }

    private void OnOwnExtractsClick(object sender, RoutedEventArgs e) => UpdateCurrentExtracts();

    private void OnExtractSelected(object sender, SelectionChangedEventArgs e)
    {
        var extract = (ExtractList.SelectedItem as ExtractRow)?.Extract;
        if (extract == _highlightedExtract)
        {
            return;
        }

        _highlightedExtract = extract;
        UpdateMarkers();
        if (extract is not null && Scene.Picture is not null && !View.Area.Contains(Scene.ToMap(extract.X, extract.Z)))
        {
            LookAt(new MapPoint { X = extract.X, Z = extract.Z }, 400);
        }
    }

    // From the search box: whatever is hidden or picked now, show this one.
    public void ShowExtract(string map, MapExtract extract)
    {
        OwnExtractsCheckBox.IsChecked = false;
        (extract.Faction switch { "pmc" => PmcExtractsButton, "scav" => ScavExtractsButton, _ => AllExtractsButton }).IsChecked = true;
        ShowSidePanel(true);
        SideTabs.SelectedIndex = 0;
        PickMap(map);
        UpdateCurrentExtracts();
        ExtractList.SelectedItem = _currentExtracts.Find(r => r.Extract.Name == extract.Name);
        ExtractList.ScrollIntoView(ExtractList.SelectedItem);
    }

    public void ShowBosses(string map)
    {
        ShowSidePanel(true);
        SideTabs.SelectedItem = BossesTab;
        PickMap(map);
    }

    // Bosses

    private void UpdateBosses()
    {
        var name = ShownDetailsName is { } map ? MapNames.Display(map) : null;
        var details = ShownDetails;
        BossHeaderText.Text = name is null ? "Pick a map to see its bosses."
            : details is null ? "Couldn't load the bosses."
            : details.Bosses.Count == 0 ? $"No bosses on {name}"
            : name;
        BossList.ItemsSource = details?.Bosses.OrderByDescending(b => b.Chance).Select(ToRow).ToList();
    }

    private BossRow ToRow(BossSpawn boss)
    {
        var notes = new List<string>();
        if (boss.IsTriggered)
        {
            notes.Add("Only if something sets them off");
        }
        if (boss.FromMinutes >= 5)
        {
            notes.Add($"From {boss.FromMinutes} min in");
        }
        if (boss.Locations.Count == 0)
        {
            notes.Add("Can be anywhere");
        }

        var stats = new List<string>();
        if (boss.Health > 0)
        {
            stats.Add($"Health {boss.Health}: head {boss.HeadHealth}, chest {boss.ChestHealth}");
            stats.Add(boss.BodyArmor.Count == 0 && boss.HeadArmor.Count == 0 ? "No armour"
                : $"Armour: body {DescribeClasses(boss.BodyArmor)}, head {DescribeClasses(boss.HeadArmor)}");
        }
        var company = new List<string>();
        foreach (var guards in boss.Guards)
        {
            var isOwnKind = guards.Name == boss.Name;
            var extra = isOwnKind ? 1 : 0;
            var count = guards.Min == guards.Max ? $"{guards.Max + extra}" : $"{guards.Min + extra} to {guards.Max + extra}";
            if (isOwnKind)
            {
                stats.Add($"In groups of {count}");
            }
            else
            {
                company.Add($"{count}x {guards.Name}");
            }
        }
        if (company.Count > 0)
        {
            stats.Add($"With {string.Join(", ", company)}");
        }
        return new BossRow(
            boss.Name, boss.Chance * 100, FormatPercent(boss.Chance), string.Join("\n", stats), string.Join(". ", notes), boss.PictureLink,
            _currentMapName is not null && RaidPlanner.QuestsAbout(boss, _quests, _currentMapName) is { Count: > 0 } quests
                ? $"For {string.Join(", ", quests)}" : string.Empty);
    }

    private static string DescribeClasses(List<int> classes) =>
        classes.Count switch { 0 => "none", 1 => $"class {classes[0]}", _ => $"class {classes[0]} to {classes[^1]}" };

    // Null if nobody has reported them lately.
    public void SetGoonReport(GoonReport? report)
    {
        _goonReport = report;
        GoonPanel.Visibility = report is null ? Visibility.Collapsed : Visibility.Visible;
        GoonText.Text = report is null ? string.Empty : $"{GoonReportRepository.Describe(report, DateTime.UtcNow)}. They move between maps.";
    }

    private void OnGoonMapClick(object sender, RoutedEventArgs e) => PickMap(_goonReport!.Map);

    private static string FormatPercent(double chance) => $"{Math.Round(chance * 100)}%";

    // PMC spawns

    // Turned on by itself at the start of a PMC raid and off again when it's
    // old news, unless the player has set it by hand since.
    private void ShowSpawnsForRaid(bool show)
    {
        if (show != _areSpawnsShownForRaid)
        {
            _areSpawnsShownForRaid = show;
            _spawnsCheckBox.IsChecked = show;
            UpdateSpawns();
            UpdateMarkers();
        }
    }

    // In PvE the other PMCs are bots, which don't use these.
    private bool AreSpawnsFresh =>
        _currentRaid is { IsScav: false } raid && _gameMode != GameMode.Pve && DateTime.Now - raid.StartedAt < SpawnsMatterFor;

    // Every spawn but the player's own, nearest first when their position is known.
    private List<MapPoint> OtherSpawns()
    {
        var spawns = ShownDetails?.PmcSpawns ?? new();
        var own = _trail.Count > 0 && !IsShowingAnotherMap ? PmcSpawns.FindOwn(spawns, ToPoint(_trail[0])) : null;
        var others = spawns.Where(s => s != own);
        return PositionOnShownMap is { } position ? others.OrderBy(s => PmcSpawns.Distance(s, ToPoint(position))).ToList() : others.ToList();
    }

    private void UpdateSpawns()
    {
        var nearest = PositionOnShownMap is { } position && AreSpawnsFresh
            ? OtherSpawns().Take(3).Select(s => DescribeFrom(position, s)).ToList()
            : new();
        SpawnText.Text = nearest.Count == 0 ? string.Empty
            : $"PMCs may have started here (blue): {string.Join("; ", nearest)}. " +
              $"The map has {ShownDetails!.PmcSpawns.Count} starting areas for {ShownDetails.Players} PMCs.";
        SpawnText.Visibility = nearest.Count > 0 && _spawnsCheckBox.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }
}
