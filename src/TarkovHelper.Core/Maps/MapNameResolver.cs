namespace TarkovHelper.Core.Maps;

// Maps EFT's internal Location: id (from application.log, e.g. "bigmap")
// to tarkov.dev's normalizedName (e.g. "customs") used as the key into
// maps.json calibration data. Verified against SPT server location
// base.json files and tarkov-data-manager's update-maps.mjs (the code that
// populates the GraphQL API's own nameId field from the same BSG data) -
// the log's raw Location: string IS the API's nameId by design.
public static class MapNameResolver
{
    private static readonly Dictionary<string, string> NameIdToNormalizedName = new(StringComparer.Ordinal)
    {
        ["bigmap"] = "customs",
        ["factory4_day"] = "factory",
        ["factory4_night"] = "factory",
        ["Woods"] = "woods",
        ["Shoreline"] = "shoreline",
        ["Interchange"] = "interchange",
        ["RezervBase"] = "reserve",
        ["Lighthouse"] = "lighthouse",
        ["TarkovStreets"] = "streets-of-tarkov",
        ["laboratory"] = "the-lab",
        // Verified against tarkov.dev's /maps data (nameId field): Lab's
        // blackout variant and Ground Zero's tutorial variant are real
        // distinct Location: values EFT can log, just like factory4_night
        // and Sandbox_high above - without an entry here, MapLoaded's
        // normalizedName would be null for these two raid variants and the
        // map window would simply never update for them at all (see
        // MainWindow's MapLoaded handler's null guard).
        ["laboratory_dark"] = "the-lab",
        ["Sandbox"] = "ground-zero",
        ["Sandbox_high"] = "ground-zero",
        ["Sandbox_start"] = "ground-zero",
        ["Labyrinth"] = "the-labyrinth",
        // From the same nameId field. End of the Line has extracts but no
        // map image in tarkov-dev's maps.json yet (December 2026).
        ["Icebreaker"] = "icebreaker",
        ["Terminal"] = "terminal",
        ["End_of_line"] = "end-of-the-line",
        // Scene names, for a scene file that isn't in ScenePathToNameId.
        ["factory_day"] = "factory",
        ["woods"] = "woods",
        ["shoreline"] = "shoreline",
        ["Shopping_Mall"] = "interchange",
        ["city"] = "streets-of-tarkov",
        ["sandbox"] = "ground-zero",
        ["Sandbox_SL"] = "ground-zero",
    };

    // Raids that tarkov.dev lists as a map of their own, with other bosses
    // and raid times. They share the image, extracts and quest markers of the
    // ordinary map, so only MapDetails is looked up by this.
    private static readonly Dictionary<string, string> NameIdToVariantName = new(StringComparer.Ordinal)
    {
        ["factory4_night"] = "night-factory",
        ["laboratory_dark"] = "the-lab-dark",
        ["Sandbox_high"] = "ground-zero-21",
    };

    // The file the game loads for each map, from tarkov.dev's scenePath. It's
    // the first thing the log says about a raid, and for PvE and offline raids
    // the only thing.
    private static readonly Dictionary<string, string> ScenePathToNameId = new(StringComparer.OrdinalIgnoreCase)
    {
        ["maps/factory_day_preset.bundle"] = "factory4_day",
        ["maps/factory_night_preset.bundle"] = "factory4_night",
        ["maps/customs_preset.bundle"] = "bigmap",
        ["maps/woods_preset.bundle"] = "Woods",
        ["maps/lighthouse_preset.bundle"] = "Lighthouse",
        ["maps/shoreline_preset.bundle"] = "Shoreline",
        ["maps/rezerv_base_preset.bundle"] = "RezervBase",
        ["maps/shopping_mall.bundle"] = "Interchange",
        ["maps/city_preset.bundle"] = "TarkovStreets",
        ["maps/laboratory_preset.bundle"] = "laboratory",
        ["maps/laboratory_dark_preset.bundle"] = "laboratory_dark",
        ["maps/sandbox_preset.bundle"] = "Sandbox",
        ["maps/sandbox_high_preset.bundle"] = "Sandbox_high",
        ["maps/sandbox_start_preset.bundle"] = "Sandbox_start",
        ["maps/labyrinth_preset.bundle"] = "Labyrinth",
        ["maps/icebreaker.bundle"] = "Icebreaker",
        ["maps/terminal_preset.bundle"] = "Terminal",
        ["maps/end_of_line_preset.bundle"] = "End_of_line",
    };

    public static string? FromScenePath(string scenePath) => ScenePathToNameId.GetValueOrDefault(scenePath);

    public static string? ToVariantName(string nameId) => NameIdToVariantName.GetValueOrDefault(nameId) ?? ToNormalizedName(nameId);

    public static string? ToNormalizedName(string nameId) =>
        NameIdToNormalizedName.TryGetValue(nameId, out var normalizedName) ? normalizedName : null;
}
