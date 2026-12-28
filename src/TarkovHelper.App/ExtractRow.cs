using System.Windows.Media;
using TarkovHelper.Core;
using TarkovHelper.Core.Models;
using TarkovHelper.Core.Position;

namespace TarkovHelper.App;

public class ExtractRow
{
    // tarkov.dev has one set of extracts, with nothing about the season's changes.
    public const string SeasonWarning =
        "PvP Season changes which extracts are open, and this data doesn't include that. " +
        "Check the list in game (double-tap O) before relying on one.";

    private ExtractRow(MapExtract extract, PlayerPosition? player, bool isUncertain)
    {
        Extract = extract;
        IsUncertain = isUncertain;
        FromPlayer = player is { } position ? RelativePosition.Of(extract.X, extract.Z, position) : null;
    }

    public MapExtract Extract { get; }

    // The game shows "??:??:??" next to it.
    public bool IsUncertain { get; }
    public RelativePosition? FromPlayer { get; }

    // Empty until the player's position is known.
    public string Distance => FromPlayer is { } from ? $"{from.Arrow} {from.Metres} m, {from.Direction}" : string.Empty;

    public string Label => Extract.Name +
        (Extract.IsPaid ? " - costs money, check the price in game"
            : Extract.RequiredItemName is { } item ? $" - needs {item}"
            : string.Empty) +
        (IsUncertain ? " - may be closed" : string.Empty);

    // Same colours as the dots on the map.
    public System.Windows.Media.Brush Brush => Extract.Faction switch
    {
        "pmc" => PmcBrush,
        "scav" => ScavBrush,
        _ => SharedBrush,
    };

    private static readonly System.Windows.Media.Brush PmcBrush = ToBrush(MapWindow.PmcExtractColor);
    private static readonly System.Windows.Media.Brush ScavBrush = ToBrush(MapWindow.ScavExtractColor);
    private static readonly System.Windows.Media.Brush SharedBrush = ToBrush(MapWindow.SharedExtractColor);

    internal static System.Windows.Media.Brush ToBrush(SkiaSharp.SKColor color) =>
        new SolidColorBrush(System.Windows.Media.Color.FromRgb(color.Red, color.Green, color.Blue));

    // faction is "pmc", "scav" or null for everyone's. Nearest first if
    // player is given, otherwise by name.
    public static List<ExtractRow> For(IEnumerable<MapExtract> extracts, string? faction, PlayerPosition? player = null) =>
        Sort(extracts.Where(e => IsUsableBy(e, faction)).Select(e => new ExtractRow(e, player, isUncertain: false)));

    // The ones the player has been given this raid.
    public static List<ExtractRow> For(IEnumerable<RaidExtract> extracts, PlayerPosition? player) =>
        Sort(extracts.Select(e => new ExtractRow(e.Extract, player, e.IsUncertain)));

    private static List<ExtractRow> Sort(IEnumerable<ExtractRow> rows) =>
        rows.OrderBy(r => r.FromPlayer?.Metres)
            .ThenBy(r => r.Label)
            .DistinctBy(r => (r.Label, r.Extract.Faction))
            .ToList();

    public static bool IsUsableBy(MapExtract extract, string? faction) =>
        faction is null || extract.Faction == faction || extract.Faction == "shared";
}
