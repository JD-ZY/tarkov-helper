namespace TarkovHelper.Core;

public class WindowPlace
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool IsMaximized { get; set; }
}

// Where the small map goes. Not the other corners: the game shows its list of
// extracts at the top right and its pop-ups at the bottom right.
public enum OverlayPlace
{
    TopLeft,
    Left,
    BottomLeft,
    Right,
}

// A spot the player named on a map.
public class MapNote
{
    // A MapNames.BaseName.
    public string Map { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public float X { get; set; }
    public float Z { get; set; }
}

public enum MapInFront
{
    // Only when there's one screen: with two, the map is already visible.
    Automatic,
    Always,
    Never,
}

// How the app looks and what it shows, as the player left it.
public class DisplaySettings
{
    public WindowPlace? MainWindow { get; set; }
    public WindowPlace? MapWindow { get; set; }
    public bool AlwaysOnTop { get; set; }
    public bool HasSeenWelcome { get; set; }

    // How big text and buttons are, 1 being normal.
    public double TextScale { get; set; } = 1;

    // The map in a window of its own instead of a page, for a second screen.
    public bool IsMapInOwnWindow { get; set; }
    public MapInFront BringMapToFront { get; set; }
    public bool FollowPlayer { get; set; } = true;

    // Which of PvP Season's perks the player picked on the season page.
    public List<string> SeasonPerks { get; set; } = new();

    public List<MapNote> MapNotes { get; set; } = new();

    // What the map shows.
    public bool ShowNotes { get; set; } = true;
    public bool ShowExtracts { get; set; } = true;
    public bool ShowTransits { get; set; } = true;
    public bool ShowQuests { get; set; } = true;
    public bool ShowDangers { get; set; } = true;
    public bool ShowBosses { get; set; } = true;
    public bool ShowSniperScavs { get; set; } = true;
    public bool ShowScavs { get; set; }
    public bool ShowLocks { get; set; }
    public bool ShowPadlocks { get; set; }
    public bool ShowMortars { get; set; } = true;
    public bool ShowSwitches { get; set; } = true;
    public bool ShowGuns { get; set; }
    public bool ShowTrail { get; set; } = true;
    public bool ShowRings { get; set; }
    public bool ShowPlaceNames { get; set; } = true;
    public bool ShowBestLoot { get; set; }
    public bool ShowOtherLoot { get; set; }
    public bool ShowWantedItems { get; set; }

    // The small map on top of the game.
    public bool IsOverlayOn { get; set; }
    public double OverlaySize { get; set; } = 320;
    public double OverlayOpacity { get; set; } = 0.85;

    // Metres across.
    public double OverlayRange { get; set; } = 300;

    public OverlayPlace OverlayPlace { get; set; }

    // Show what an item is worth on top of the game when it's looked up,
    // instead of bringing the app to the front.
    public bool ShowCardInGame { get; set; } = true;

    // A card over the game while a map loads, with what to do there.
    public bool ShowBriefing { get; set; } = true;
}
