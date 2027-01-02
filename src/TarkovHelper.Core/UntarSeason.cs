using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// The season of December 2026 and what tarkov.dev doesn't say about it. All
// written by hand, and only right for this one season.
public static partial class UntarSeason
{
    public const string Id = "6ae4930d8814ccf1cd045e5b";

    // From tarkov.dev. The next season has other quests and rules.
    private static readonly DateTime EndsAt = new(2027, 6, 30, 9, 0, 0, DateTimeKind.Utc);

    public static bool IsOn(GameMode mode, DateTime utcNow) => mode == GameMode.PvpSeason && utcNow < EndsAt;

    private const string Gps = "Needs a GPS navigator";
    private const string NoBackpack = "No backpack allowed, not even an empty one";
    private const string OpensLater = "Opens later in the raid";
    private const string ClimbingGear = "Needs a Red Rebel ice pick and paracord, and no body armour";

    // What the season asks for at an extract. Reported is for what guides
    // disagree on, or what only some of them say.
    //
    // From five guides in January 2027 (patch 1.4.0.1), and the game's own list
    // in 26 real raids. That list backs up Endurance 5, no backpack at the UN
    // post, and which ones still show "??:??:??" early on.
    private static readonly Dictionary<(string Map, string Extract), (string? Sure, string? Reported)> ExtractRules = new()
    {
        [("customs", "Trailer Park")] = (Gps, null),
        [("customs", "ZB-1011")] = (OpensLater, "about 10 minutes in"),
        [("customs", "ZB-1013")] = ("Needs the power on and a key", null),
        [("customs", "Railroad to Reserve")] = (OpensLater, "about 10 minutes in, and for solo players only"),

        [("woods", "Outskirts")] = (Gps, null),
        [("woods", "Village Ford")] = (null, "needs Endurance 7"),
        [("woods", "Abandoned UN Post")] = (NoBackpack, null),
        [("woods", "ZB-016")] = (OpensLater, null),
        [("woods", "RUAF Gate")] = (OpensLater, "for solo players only"),

        [("interchange", "Roadside Pipeline")] = (NoBackpack, "for solo players only, and needs Strength 7"),
        [("interchange", "Exit to Railway")] = (null, "needs Strength 7"),
        [("interchange", "Railway Exfil")] = (OpensLater, "about 15 minutes in"),
        [("interchange", "Saferoom Exfil")] = ("Needs the power on and a keycard", null),

        [("ground-zero", "Nakatani Basement Stairs")] = ("Needs Endurance 5", null),
        [("ground-zero", "Meat Truck Hatch")] = (NoBackpack, "for solo players only"),
        [("ground-zero", "Emercom Checkpoint")] = (OpensLater, "about 15 minutes in"),

        [("shoreline", "Tunnel")] = (null, "needs Intellect 7"),
        [("shoreline", "Path to Lighthouse")] = (Gps, null),
        [("shoreline", "Railway Bridge")] = (OpensLater, "about 10 minutes in, and for solo players only"),
        [("shoreline", "Pier Boat")] = ("Only when the boat is there", null),
        [("shoreline", "Climber's Trail")] = (ClimbingGear, null),

        [("streets-of-tarkov", "Collapsed Crane")] = (null, "needs Perception 15, or 7 according to one guide"),
        [("streets-of-tarkov", "Crash Site")] = (null, "opens later in the raid"),
        [("streets-of-tarkov", "Damaged House")] = (null, "opens later in the raid"),
        [("streets-of-tarkov", "Stylobate Building Elevator")] = (null, "opens later in the raid"),
        [("streets-of-tarkov", "Sewer River")] = (null, "no backpack allowed"),

        [("lighthouse", "Southern Road")] = (null, "opens later in the raid"),
        [("lighthouse", "Passage to Shoreline")] = (null, "no backpack allowed"),
        [("lighthouse", "Mountain Pass")] = (ClimbingGear, null),
    };

    // Adds the season's rules to the extracts, and takes out those for a PMC
    // and a Scav together: they're switched off this season.
    public static void ApplyTo(Dictionary<string, List<MapExtract>> extractsByMap)
    {
        foreach (var (map, extracts) in extractsByMap)
        {
            extracts.RemoveAll(e => e.Name.Contains("(Co-op)", StringComparison.OrdinalIgnoreCase));
            foreach (var extract in extracts.Where(e => e.Faction != "scav"))
            {
                if (ExtractRules.TryGetValue((MapNames.BaseName(map), extract.Name), out var rule))
                {
                    var text = string.Join(". ",
                        new[] { rule.Sure, rule.Reported is null ? null : $"Players say: {rule.Reported}" }.OfType<string>());

                    // Nobody says whether Scavs have to keep to it too.
                    extract.Rule = extract.Faction == "shared" ? $"For PMCs: {char.ToLowerInvariant(text[0])}{text[1..]}" : text;
                }
            }
        }
    }
}
