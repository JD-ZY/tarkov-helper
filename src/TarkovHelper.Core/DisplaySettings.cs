namespace TarkovHelper.Core;

public class WindowPlace
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool IsMaximized { get; set; }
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

    // The map in a window of its own instead of a page, for a second screen.
    public bool IsMapInOwnWindow { get; set; }
    public MapInFront BringMapToFront { get; set; }
    public bool FollowPlayer { get; set; } = true;

    // What the map shows.
    public bool ShowExtracts { get; set; } = true;
    public bool ShowTransits { get; set; } = true;
    public bool ShowQuests { get; set; } = true;
    public bool ShowDangers { get; set; } = true;
    public bool ShowBosses { get; set; } = true;
    public bool ShowLocks { get; set; }
    public bool ShowSwitches { get; set; } = true;
    public bool ShowGuns { get; set; }
    public bool ShowTrail { get; set; } = true;
    public bool ShowPlaceNames { get; set; } = true;
    public bool ShowBestLoot { get; set; }
    public bool ShowOtherLoot { get; set; }

    // The small map on top of the game.
    public bool IsOverlayOn { get; set; }
    public double OverlaySize { get; set; } = 320;
    public double OverlayOpacity { get; set; } = 0.85;

    // Metres across.
    public double OverlayRange { get; set; } = 300;

    // "TopLeft", "TopRight", "BottomLeft" or "BottomRight".
    public string OverlayCorner { get; set; } = "TopLeft";
}
