namespace TarkovHelper.Core;

// Something the search box at the top can find. OtherName is what else it
// goes by, e.g. an item's short name in game.
public record SearchEntry(string Name, string? OtherName, string Kind, object Target);

public static class QuickSearch
{
    // The best matches first. Every word has to be in the name somewhere.
    public static List<SearchEntry> Find(IEnumerable<SearchEntry> entries, string query, int max)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0)
        {
            return new List<SearchEntry>();
        }

        var whole = string.Join(' ', words);
        return entries
            .Select(e => (Entry: e, Rank: RankOf(e, whole, words)))
            .Where(x => x.Rank is not null)
            .OrderBy(x => x.Rank)
            .ThenBy(x => x.Entry.Name.Length)
            .ThenBy(x => x.Entry.Name, StringComparer.OrdinalIgnoreCase)
            .Take(max)
            .Select(x => x.Entry)
            .ToList();
    }

    // Lower is better, null is no match.
    private static int? RankOf(SearchEntry entry, string whole, string[] words)
    {
        const StringComparison ignoreCase = StringComparison.OrdinalIgnoreCase;
        if (entry.Name.Equals(whole, ignoreCase) || entry.OtherName?.Equals(whole, ignoreCase) == true)
        {
            return 0;
        }
        if (entry.Name.StartsWith(whole, ignoreCase))
        {
            return 1;
        }
        if (words.All(w => StartsAWord(entry.Name, w)))
        {
            return 2;
        }
        return words.All(w => entry.Name.Contains(w, ignoreCase)) || entry.OtherName?.Contains(whole, ignoreCase) == true ? 3 : null;
    }

    private static bool StartsAWord(string name, string word)
    {
        for (var at = name.IndexOf(word, StringComparison.OrdinalIgnoreCase); at >= 0; at = name.IndexOf(word, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            if (at == 0 || !char.IsLetterOrDigit(name[at - 1]))
            {
                return true;
            }
        }
        return false;
    }
}
