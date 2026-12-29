namespace TarkovHelper.Core.Maps;

public static class MapNames
{
    // tarkov.dev lists some variants of a map separately (night, dark, by
    // player level), but there's only one map image for them.
    //
    // Real bug this fixed: quest objectives tagged with a variant never
    // matched the map being shown, so their markers silently disappeared -
    // e.g. 14 night-Factory quests, and Ground Zero for higher-level players.
    private static readonly Dictionary<string, string> Variants = new(StringComparer.Ordinal)
    {
        ["ground-zero-21"] = "ground-zero",
        ["ground-zero-tutorial"] = "ground-zero",
        ["night-factory"] = "factory",
        ["the-lab-dark"] = "the-lab",
    };

    public static string BaseName(string normalizedName) => Variants.GetValueOrDefault(normalizedName, normalizedName);

    // "end-of-the-line" -> "End of the Line". The 21 in "ground-zero-21" is a
    // player level, and on its own reads like a map number.
    public static string Display(string normalizedName) =>
        string.Join(' ', normalizedName.Split('-', StringSplitOptions.RemoveEmptyEntries)
            .Select((word, i) => word == "21" ? "21+" : i > 0 && (word is "of" or "the") ? word : char.ToUpperInvariant(word[0]) + word[1..]));
}
