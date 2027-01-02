using System.Windows.Media;
using TarkovHelper.Core;
using TarkovHelper.Core.Models;
using TarkovHelper.Core.Position;

namespace TarkovHelper.App;

public class ExtractRow
{
    // tarkov.dev leaves out the ones that are shut all season, but not every
    // raid has all the others.
    public const string SeasonWarning =
        "You don't get all of these in every raid, and PvP Season asks for something at many of them. " +
        "Check the list in game (double-tap O) before relying on one.";

    private ExtractRow(MapExtract extract, PlayerPosition? player, bool isUncertain, string? faction = null)
    {
        Extract = extract;
        Faction = faction ?? extract.Faction;
        IsUncertain = isUncertain;
        FromPlayer = player is { } position ? RelativePosition.Of(extract.X, extract.Z, position) : null;
    }

    public MapExtract Extract { get; }

    // "pmc", "scav" or "shared".
    public string Faction { get; }

    // The game shows "??:??:??" next to it.
    public bool IsUncertain { get; }
    public RelativePosition? FromPlayer { get; }

    // Empty until the player's position is known.
    public string Distance => FromPlayer?.Text ?? string.Empty;

    public string Name => Extract.Name;

    // What it takes to use it, or empty.
    public string Note => string.Join(". ", new[]
    {
        Extract.PaidWith is { } money ? $"Costs {money}: check the price in game" : Extract.RequiredItemName is { } item ? $"Needs {item}" : null,
        Extract.Rule,
        Extract.IsHeldByUn ? "Held by the UN: shut if they've turned on you" : null,
        IsUncertain ? "May be closed" : null,
    }.OfType<string>());

    public string Label => Note.Length == 0 ? Name : $"{Name} ({char.ToLowerInvariant(Note[0])}{Note[1..]})";

    // Same colours as the dots on the map.
    public System.Windows.Media.Brush Brush => Faction switch
    {
        "pmc" => PmcBrush,
        "scav" => ScavBrush,
        _ => SharedBrush,
    };

    private static readonly System.Windows.Media.Brush PmcBrush = ToBrush(MapScene.PmcColor);
    private static readonly System.Windows.Media.Brush ScavBrush = ToBrush(MapScene.ScavColor);
    private static readonly System.Windows.Media.Brush SharedBrush = ToBrush(MapScene.SharedColor);

    internal static System.Windows.Media.Brush ToBrush(SkiaSharp.SKColor color) =>
        new SolidColorBrush(System.Windows.Media.Color.FromRgb(color.Red, color.Green, color.Blue));

    // faction is "pmc", "scav" or null for everyone's. Nearest first if
    // player is given, otherwise by name.
    public static List<ExtractRow> For(IEnumerable<MapExtract> extracts, string? faction, PlayerPosition? player = null) =>
        Sort(Merge(extracts.Where(e => IsUsableBy(e, faction)))
            .Select(e => new ExtractRow(e.Extract, player, isUncertain: false, e.Faction)));

    // One that both sides can use is often listed once for each of them.
    private static List<(MapExtract Extract, string Faction)> Merge(IEnumerable<MapExtract> extracts)
    {
        var merged = new List<(MapExtract Extract, string Faction)>();

        // A PMC's first, as only those have the season's rules.
        foreach (var extract in extracts.OrderBy(e => e.Faction == "scav"))
        {
            var same = merged.FindIndex(m => m.Extract.Name == extract.Name && Math.Abs(m.Extract.X - extract.X) + Math.Abs(m.Extract.Z - extract.Z) < 20);
            if (same < 0)
            {
                merged.Add((extract, extract.Faction));
            }
            else if (merged[same].Faction != extract.Faction)
            {
                merged[same] = (merged[same].Extract, "shared");
            }
        }
        return merged;
    }

    // The ones the player has been given this raid.
    public static List<ExtractRow> For(IEnumerable<RaidExtract> extracts, PlayerPosition? player) =>
        Sort(extracts.Select(e => new ExtractRow(e.Extract, player, e.IsUncertain)));

    private static List<ExtractRow> Sort(IEnumerable<ExtractRow> rows) =>
        rows.OrderBy(r => r.FromPlayer?.Metres)
            .ThenBy(r => r.Name)
            .DistinctBy(r => (r.Name, r.Faction))
            .ToList();

    public static bool IsUsableBy(MapExtract extract, string? faction) =>
        faction is null || extract.Faction == faction || extract.Faction == "shared";
}
