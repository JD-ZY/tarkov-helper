using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// A row of the game's own list of extracts, as read off the screen.
// IsUncertain is the game showing "??:??:??": it may turn out to be closed.
// OtherReading is a second attempt at the name.
public readonly record struct ExtractListRow(string Name, bool IsScav, bool IsUncertain, string? OtherReading = null);

public readonly record struct RaidExtract(MapExtract Extract, bool IsUncertain);

// Which extracts the player has this raid, going by the game's list. That's
// on screen for a few seconds, so it's read several times, and a name that's
// unreadable in one reading is usually fine in the next.
public class RaidExtractList
{
    private const double MinSimilarity = 0.7;
    private const double MinSimilarityForOtherFaction = 0.9;

    // What the game calls these, where tarkov.dev has another name. All seen
    // on real screens.
    private static readonly Dictionary<string, string> GameNames = new()
    {
        ["UN Roadblock North"] = "Northern UN Roadblock",
        ["UN Roadblock South"] = "UN Roadblock",
        ["ZB-1013"] = "ZB-013",
        ["Cardinal Parking"] = "Cardinal Apartment Complex", // and "Parking", on a second line
    };

    private readonly Dictionary<MapExtract, (int Seen, int Uncertain)> _showing = new();
    private int _readings;
    private int _mostRows;
    private List<string> _unknownThisTime = new();

    // Empty until the list has been read.
    public List<RaidExtract> Extracts { get; private set; } = new();

    // Names on the list that aren't in the map data.
    public List<string> Unknown { get; private set; } = new();

    public void Add(IReadOnlyCollection<ExtractListRow> rows, IReadOnlyCollection<MapExtract> mapExtracts)
    {
        if (rows.Count == 0)
        {
            return;
        }

        var (matches, unknown) = Match(rows, mapExtracts);
        _readings++;
        foreach (var match in matches)
        {
            var (seen, uncertain) = _showing.GetValueOrDefault(match.Extract);
            _showing[match.Extract] = (seen + 1, uncertain + (match.IsUncertain ? 1 : 0));
        }

        if (rows.Count > _mostRows || (rows.Count == _mostRows && unknown.Count < _unknownThisTime.Count))
        {
            _mostRows = rows.Count;
            _unknownThisTime = unknown;
        }

        // One reading with fewer than before is most likely the list closing.
        if (_showing.Count > 0 && (_readings > 1 || _showing.Count >= Extracts.Count))
        {
            Extracts = _showing.Where(s => s.Value.Seen * 3 >= _readings)
                .Select(s => new RaidExtract(s.Key, s.Value.Uncertain * 2 >= s.Value.Seen))
                .ToList();
            Unknown = _unknownThisTime;
        }
    }

    // The list has gone from the screen. It may say something else next time.
    public void OnClosed()
    {
        _showing.Clear();
        _readings = 0;
        _mostRows = 0;
        _unknownThisTime = new();
    }

    public void Clear()
    {
        OnClosed();
        Extracts = new();
        Unknown = new();
    }

    // Each extract goes with at most one row, clearest first.
    internal static (List<RaidExtract> Matches, List<string> Unknown) Match(
        IReadOnlyCollection<ExtractListRow> rows, IReadOnlyCollection<MapExtract> mapExtracts)
    {
        // The game gives PMCs some extracts tarkov.dev has down as Scav ones
        // (Crossroads, for one), so those are possible but less likely.
        var names = mapExtracts.Select(e => e.Name).Distinct().ToList();
        double ScoreRow(ExtractListRow row, string name)
        {
            var isRightFaction = mapExtracts.Any(e => e.Name == name && IsFor(e, row.IsScav));
            var similarity = isRightFaction ? MinSimilarity : MinSimilarityForOtherFaction;
            return Math.Max(Score(row.Name, name, similarity), row.OtherReading is { } other ? Score(other, name, similarity) : 0);
        }

        var pairs = rows.SelectMany((row, index) => names.Select(name => (Row: row, Index: index, Name: name, Score: ScoreRow(row, name))))
            .Where(p => p.Score > 0)
            .OrderByDescending(p => p.Score);

        var matches = new List<RaidExtract>();
        var usedRows = new HashSet<int>();
        var usedNames = new HashSet<string>();
        foreach (var pair in pairs)
        {
            if (usedRows.Contains(pair.Index) || usedNames.Contains(pair.Name))
            {
                continue;
            }

            usedRows.Add(pair.Index);
            usedNames.Add(pair.Name);

            var sameName = mapExtracts.Where(e => e.Name == pair.Name).ToList();
            matches.Add(new RaidExtract(sameName.Find(e => IsFor(e, pair.Row.IsScav)) ?? sameName[0], pair.Row.IsUncertain));
        }

        return (matches, rows.Where((_, index) => !usedRows.Contains(index)).Select(r => r.Name).ToList());
    }

    private static bool IsFor(MapExtract extract, bool isScav) => extract.Faction == "shared" || extract.Faction == (isScav ? "scav" : "pmc");

    // How much of the text this extract's name accounts for, or 0 if it's
    // not close enough. Longer names win, or "UN Roadblock" would be found in
    // "Northern UN Roadblock".
    private static double Score(string text, string name, double minSimilarity)
    {
        var best = Score(text, name, minSimilarity, isGameName: false);
        return GameNames.TryGetValue(name, out var gameName) ? Math.Max(best, Score(text, gameName, minSimilarity, isGameName: true)) : best;
    }

    private static double Score(string text, string name, double minSimilarity, bool isGameName)
    {
        // Numbers are all that separates some of them ("Gate 0", "Gate 3").
        var number = Digits(name);
        if (number.Length > 0 && !Digits(text).Contains(number))
        {
            return 0;
        }

        var wanted = Simplify(name);
        var given = Simplify(text);
        var distance = DistanceWithin(wanted, given);
        return distance > wanted.Length * (1 - minSimilarity) || wanted.Length < given.Length * 0.45
            ? 0
            : wanted.Length - 2 * distance + (isGameName ? 0.5 : 0);
    }

    private static string Digits(string text) => string.Concat(text.Where(char.IsAsciiDigit));

    // Letters and digits only, with those that get mistaken for each other
    // made the same.
    private static string Simplify(string text) =>
        string.Concat(text.ToLowerInvariant().Where(char.IsLetterOrDigit).Select(c => c switch
        {
            '2' or '7' => 'z',
            '8' or '6' => 'b',
            '0' => 'o',
            '1' or 'i' => 'l',
            '5' => 's',
            _ => c,
        }));

    // Changes needed to find wanted somewhere in text, whatever is around it:
    // what shows through the list tends to get read as a few extra letters.
    private static int DistanceWithin(string wanted, string text)
    {
        var previous = new int[text.Length + 1];
        for (var i = 1; i <= wanted.Length; i++)
        {
            var current = new int[text.Length + 1];
            current[0] = i;
            for (var j = 1; j <= text.Length; j++)
            {
                current[j] = Math.Min(
                    Math.Min(current[j - 1], previous[j]) + 1,
                    previous[j - 1] + (wanted[i - 1] == text[j - 1] ? 0 : 1));
            }
            previous = current;
        }

        return previous.Min();
    }
}
