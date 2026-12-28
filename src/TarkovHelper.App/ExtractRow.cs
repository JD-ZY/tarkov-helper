using System.Windows.Media;
using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

public class ExtractRow
{
    // tarkov.dev has one set of extracts, with nothing about the season's changes.
    public const string SeasonWarning =
        "PvP Season changes which extracts are open, and this data doesn't include that. " +
        "Check the list in game (double-tap O) before relying on one.";

    private ExtractRow(MapExtract extract) => Extract = extract;

    public MapExtract Extract { get; }

    public string Label => Extract.Name +
        (Extract.IsPaid ? " - costs money, check the price in game"
            : Extract.RequiredItemName is { } item ? $" - needs {item}"
            : string.Empty);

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

    private static System.Windows.Media.Brush ToBrush(SkiaSharp.SKColor color) =>
        new SolidColorBrush(System.Windows.Media.Color.FromRgb(color.Red, color.Green, color.Blue));

    // faction is "pmc", "scav" or null for everyone's.
    public static List<ExtractRow> For(IEnumerable<MapExtract> extracts, string? faction) =>
        extracts.Where(e => IsUsableBy(e, faction))
            .Select(e => new ExtractRow(e))
            .DistinctBy(r => (r.Label, r.Extract.Faction))
            .OrderBy(r => r.Label)
            .ToList();

    public static bool IsUsableBy(MapExtract extract, string? faction) =>
        faction is null || extract.Faction == faction || extract.Faction == "shared";
}
