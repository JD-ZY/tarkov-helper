using System.Windows.Threading;
using TarkovHelper.Core;
using TarkovHelper.Core.Logs;
using TarkovHelper.Core.Maps;

namespace TarkovHelper.App;

// A card over the game while a map loads: what to do there, what to bring and
// which bosses there may be.
public partial class MainWindow
{
    // The quickest of 211 real raids started 32 seconds after its map began to load.
    private const int BriefingSeconds = 25;
    private const int ShoppingListSeconds = 180;

    private readonly DispatcherTimer _briefingTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private OverlayCard? _briefingCard;
    private RaidBriefing? _briefing;
    private int _briefingSecondsLeft;

    private void StartBriefing(MapLoadingEventArgs e)
    {
        StopBriefing();

        // Not for the raids already in the log when the app is opened.
        if (!_settings.Display.ShowBriefing || DateTime.Now - e.Time > TimeSpan.FromSeconds(30) ||
            MapNameResolver.ToVariantName(e.MapNameId) is not { } map)
        {
            return;
        }

        // Quests from another mode would be wrong, so none until they've loaded.
        var tasks = _isLoaded && _allTasksMode == _currentGameMode ? _allTasks : new();
        _briefing = RaidBriefing.Build(tasks, map, _mapDetails.GetValueOrDefault(map), _goonReport);
        if (_briefing is not null)
        {
            _briefingSecondsLeft = BriefingSeconds;
            _briefingTimer.Start();
            UpdateBriefing(WindowTools.FindGameInFront());
        }
    }

    // Only counts the time it could be seen: many players look at something
    // else while a map loads. gameInFront is null while they do.
    private void UpdateBriefing(IntPtr? gameInFront)
    {
        if (_briefing is not { } briefing || _briefingSecondsLeft <= 0)
        {
            StopBriefing();
            return;
        }

        if (gameInFront is not { } game)
        {
            _briefingCard?.Hide();
            return;
        }

        _briefingSecondsLeft--;
        if (_briefingCard is not { IsVisible: true })
        {
            _briefingCard ??= new OverlayCard();
            _briefingCard.ShowBriefing(WindowTools.PlaceOf(game), briefing);
        }
    }

    // Asked for with a key: the raid, or outside one the build the player is
    // buying parts for.
    private void ToggleRaidCard()
    {
        if (_briefingCard is { IsVisible: true })
        {
            StopBriefing();
            return;
        }

        if (!_isInRaid && _shoppingList is { } list)
        {
            ShowOnCard(list, ShoppingListSeconds);
            return;
        }

        if (!_isLoaded || _allTasksMode != _currentGameMode || _map.DescribeRaid() is not { } card)
        {
            ShowCard("Nothing to show yet", "Your quests or the map haven't loaded.");
            return;
        }

        ShowOnCard(card, BriefingSeconds);
    }

    private void ShowOnCard(RaidBriefing card, int seconds)
    {
        _briefing = card;
        _briefingSecondsLeft = seconds;
        _briefingTimer.Start();
        UpdateBriefing(WindowTools.FindGameInFront());
    }

    private void StopBriefing()
    {
        _briefingTimer.Stop();
        _briefing = null;
        _briefingCard?.Hide();
    }
}
