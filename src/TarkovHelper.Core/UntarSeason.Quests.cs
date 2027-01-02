using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// The UN's quests, which tarkov.dev doesn't have yet. The IDs are the game's
// own, so the logs say when one is accepted or finished. Steps and rewards are
// from the wiki and players' guides of 2 January 2027.
public static partial class UntarSeason
{
    private const string Source =
        "tarkov.dev doesn't have this quest yet. What's here comes from the wiki and players' guides (2 January 2027).";

    private const string NoSteps =
        "Nobody has published this quest's steps yet, so they're only in the game.";

    private const string NearSpot = "The marker on the map is near the spot, not exactly on it.";
    private const string NoMarker = "There's no marker for this one yet. Use a GPS navigator in the raid and pick the quest's marker.";

    private const string SeasonPage = "https://escapefromtarkov.fandom.com/wiki/Season_2:_UNTAR_Control";
    private const string Peacekeeper = "Peacekeeper";

    private const string PeaceBegins = "6b13e179f59dfc4a9f698e8d";
    private const string LayTheCable = "6b13ebdbf644adbfe16e57c1";
    private const string Rerouting = "6b13eec0a832ab56bd9466c3";
    private const string Hydra = "6b13f16371f5d06a080fb627";
    private const string FullDisclosure = "6b13fa6dbe7c512e8d0f3feb";
    private const string Vanguard = "6b13fea5c23250c6adddf5af";

    // Only shown once the player has one, as there's nothing to say about them.
    private static readonly (string Id, string Name, string Trader)[] QuestsWithoutSteps =
    {
        ("6b1404c38be245a9ae414428", "Roll Call", Peacekeeper),
        ("6b140655c095bb4aad12b7b5", "Battlefield Grapevine - Part 1", Peacekeeper),
        ("6b140655c095bb4aad12b7b6", "Battlefield Grapevine - Part 2", Peacekeeper),
        ("6b140d01ac8a73e97bf9ba80", "Crisis of Confidence", Peacekeeper),
        ("6b1411152261ada99d8722e1", "Counterattack", Peacekeeper),
        ("6b1414143bb0f84cec2ebe0f", "Winter Fishing", Peacekeeper),
        ("6b14136a8b46caacdb160b3b", "Field Tribunal", Peacekeeper),
        ("6b14193c5dbb824fdb91bc96", "Damage Control", Peacekeeper),

        // Which trader these are from isn't known.
        ("6b153bb222aeb3a13ef81303", "A Contribution to a Worthy Cause", string.Empty),
        ("6b153bb222aeb3a13ef81304", "\"Quiet Shift!\"", string.Empty),
        ("6b153bb222aeb3a13ef81305", "A Second Life", string.Empty),
        ("6b153bb222aeb3a13ef81307", "Catch Me If You Can", string.Empty),
        ("6b153bb222aeb3a13ef81308", "A Market of Our Own", string.Empty),
        ("6b153bb222aeb3a13ef81309", "Cash in Circulation", string.Empty),
        ("6b153bb222aeb3a13ef8130a", "Unjustified Risk", string.Empty),
        ("6b153bb222aeb3a13ef8130b", "Hardware Plant", string.Empty),
        ("6b153bb222aeb3a13ef8130c", "The Powers That Be", string.Empty),
    };

    private static readonly (string Id, string Name)[] EnergyItems =
    {
        ("5672cb124bdc2d1a0f8b4568", "AA Battery"),
        ("5672cb304bdc2dc2088b456a", "D Size battery"),
        ("590a358486f77429692b2790", "Rechargeable battery"),
        ("5733279d245977289b77ec24", "Car battery"),
        ("5af0561e86f7745f5f3ad6ac", "Portable Powerbank"),
        ("5e2aee0a86f774755a234b62", "Cyclon rechargeable battery"),
        ("5e2aedd986f7746d404f3aa4", "GreenBat lithium battery"),
        ("5d03794386f77420415576f5", "6-STEN-140-M military battery"),
    };

    private static readonly string[] Scavs = { "assaultGroup", "Savage", "Marksman" };

    // Santa and Zryachiy aren't said to count.
    private static readonly string[] Bosses =
    {
        "bossBoar", "bossBully", "bossGluhar", "bossKilla", "bossKillaAgro", "bossKnight", "bossKojaniy", "bossKolontay", "bossPartisan",
        "bossSanitar", "bossTagilla", "bossTagillaAgro", "bossWedge", "followerBigPipe", "followerBirdEye",
    };

    // tarkov.dev's own version is the better one as soon as there is one.
    public static void AddQuestsTo(List<QuestTask> tasks)
    {
        var known = tasks.Select(t => t.Id).ToHashSet();
        tasks.AddRange(BuildQuests().Where(q => !known.Contains(q.Id)));
    }

    // Once it's known which quests the player has.
    public static void RemoveUnhelpfulQuests(List<QuestTask> tasks)
    {
        var ids = QuestsWithoutSteps.Select(q => q.Id).ToHashSet();
        tasks.RemoveAll(t => t.Objectives.Count == 0 && !t.IsActive && !t.IsComplete && ids.Contains(t.Id ?? string.Empty));
    }

    private static List<QuestTask> BuildQuests()
    {
        var quests = new List<QuestTask>
        {
            Quest(PeaceBegins, "Peace Begins with Me", null, "Peace_Begins_with_Me", 8000,
                new[] { "150 euros", "1x Colt M4A1 5.56x45 assault rifle", "3x AR-15 5.56x45 Colt STANAG 30-round magazine", "120x 5.56x45mm M855" },
                Kill("Eliminate Scavs on Ground Zero, Interchange, Streets of Tarkov, Customs, Woods, Shoreline or Lighthouse", 5, Scavs,
                    "ground-zero", "interchange", "streets-of-tarkov", "customs", "woods", "shoreline", "lighthouse"),
                new TaskObjective
                {
                    Type = "useItem",
                    Description = "Have a UNTAR radio on you",
                    Optional = true,
                    Items = Items(("6b1ee1fec5f32a044908fe95", "UNTAR radio")),
                    Conditions = { "Peacekeeper sells it at loyalty level 1." },
                }),

            Quest(LayTheCable, "Lay the Cable", PeaceBegins, "Lay_the_Cable", 13000,
                new[] { "750 euros", "2x Bottle of Dan Jackiel whiskey", "2x Salewa first aid kit" },
                StashEnergyItem("at the tables near the Ural truck at the Customs transit", Spot("interchange", 280, 23, 435),
                    "Against the blue wall, past the overpass."),
                StashEnergyItem("in the storage area of the UNTAR camp south of ULTRA mall", Spot("interchange", -124, 21, 245),
                    "On the white tables under the tarps, behind the long green tent.", NearSpot),
                StashEnergyItem("at the UN Checkpoint extract", Spot("customs", -336, 2, -86),
                    "In the metal cabin, by the filing cabinets."),
                StashEnergyItem("in the shack at the UNTAR observation post above new gas station", Spot("customs", 502, 7, 92),
                    "The dark metal shack with the holiday lights, next to the tall cabinet.", NearSpot)),

            Quest(Rerouting, "Rerouting...", LayTheCable, "Rerouting...", 14000,
                new[] { "1,050 euros", "5x M67 hand grenade", "3x M18 smoke grenade (Green)", "1x Briefcase with documents (Season 2)" },
                On(new TaskObjective
                {
                    Type = "findQuestItem",
                    Description = "Locate and obtain the UNTAR mobile unit's intelligence reports on Woods",
                    Zones = { Spot("woods", 220, 21, -706) },
                    Conditions =
                    {
                        "Near the Scav Bunker with the red radio tower: on the ground around the two white UN cars, on their seats or in their boots, or inside the bunker.",
                        NearSpot,
                    },
                }, "woods"),
                new TaskObjective { Type = "giveQuestItem", Description = "Hand over the intelligence reports" },
                Kill("Eliminate any targets on Woods", 10, new[] { "Any" }, "woods")),

            Quest(Hydra, "Decapitate the Hydra", Rerouting, "Decapitate_the_Hydra", 35000,
                new[]
                {
                    "1,200 euros", "2x Interceptor OTV body armor (UCP)", "Lets you buy AFAK tactical individual first aid kit from Peacekeeper (level 1)",
                    "Lets you buy Surv12 field surgical kit from Peacekeeper (level 1)",
                },
                new TaskObjective
                {
                    Type = "shoot",
                    Description = "Locate and eliminate bosses",
                    Count = 3,
                    TargetIds = Bosses.ToList(),
                    Conditions = { "Any three, in as many raids as you need. One guide says Santa and Zryachiy don't count." },
                }),

            Quest("6b153bb222aeb3a13ef81306", "In and Out", Rerouting, "In_and_Out_(2026)", 35000,
                new[] { "280,000 roubles", "2x HighCom Trooper TFO body armor (MultiCam)" },
                Plant("Stash an RB-PSP1 or RB-PSP2 key in the lockers between the PSP warehouses on Reserve", "reserve",
                    Items(("5d80cb3886f77440556dbf09", "RB-PSP1 key"), ("5d95d6fa86f77424484aa5e9", "RB-PSP2 key")),
                    Spot("reserve", 82, -11, -112), "Underground, in the corridor between the two. The lockers are blue.", NearSpot),
                Plant("Stash an RB-PSV1 or RB-PSV2 key in the yellow forklift near the PSV2 warehouse on Reserve", "reserve",
                    Items(("5d80cb5686f77440545d1286", "RB-PSV1 key"), ("5d95d6be86f77424444eb3a7", "RB-PSV2 key")),
                    Spot("reserve", 41, -11, -126), "Underground.", NearSpot),
                On(new TaskObjective
                {
                    Type = "extract",
                    Description = "Survive and extract from Reserve through the Exit to Woods",
                    Zones = { Spot("reserve", 36.5f, -6, -221.6f) },
                    Conditions = { "It only opens with a Minefield map (Reserve) on you." },
                }, "reserve")),

            Quest(FullDisclosure, "Full Disclosure", Hydra, "Full_Disclosure", 35000,
                new[]
                {
                    "1,800 euros", "2x TerraGroup Labs access keycard", "Lets you buy Propital regenerative stimulant injector from Peacekeeper (level 1)",
                },
                FindAndHandOver("Scav weapons not associated with UNTAR")
                    .Concat(FindAndHandOver("Scav body armor not associated with UNTAR"))
                    .Concat(FindAndHandOver("Scav backpacks not associated with UNTAR"))
                    .Concat(FindAndHandOver("Scav chest rigs or plate carriers not associated with UNTAR"))
                    .Concat(FindAndHandOver("face masks"))
                    .ToArray()),

            Quest(Vanguard, "Vanguard", FullDisclosure, "Vanguard", 35000,
                new[]
                {
                    "1,800 euros", "1x Intelligence folder", "1x Topographic survey maps",
                    "Lets you buy SJ1 TGLabs combat stimulant injector from Peacekeeper (level 1)", "Lets you buy Grizzly medical kit from Peacekeeper (level 1)",
                },
                Kill("Eliminate Scavs on Interchange or Streets of Tarkov", 10, Scavs, "interchange", "streets-of-tarkov"),
                Kill("Eliminate Scavs on Customs", 7, Scavs, "customs"),
                Kill("Eliminate Scavs on Shoreline", 7, Scavs, "shoreline")),

            Quest("6b14001f3b0cc59d6f029861", "Radio Silence", Vanguard, "Radio_Silence", 40000,
                new[]
                {
                    "1,500 euros", "1x GIAT FAMAS G2 5.56x45 assault rifle", "3x FN SCAR-L 5.56x45 30-round magazine",
                    "2x 5.56x45mm M855A1 ammo pack (50 pcs)", "1x Money case",
                    "Lets you buy PNB (Product 16) stimulant injector from Peacekeeper (level 1)",
                    "Lets you buy GIAT FAMAS G2 5.56x45 assault rifle from Peacekeeper (level 3)",
                },
                InstallJammer("near the Cardinal complex on Streets of Tarkov", "streets-of-tarkov", null, "On the ambulance behind the buildings.", NoMarker),
                InstallJammer("on Razvedchikov St. on Streets of Tarkov", "streets-of-tarkov", null, "By the crashed helicopter, near a transit.", NoMarker),
                WithKey(InstallJammer("inside ULTRA mall on Interchange", "interchange", Spot("interchange", 22, 28, -110), "In the EMERCOM medical unit.", NearSpot),
                    ("5ad5db3786f7743568421cce", "EMERCOM medical unit key")),
                InstallJammer("near the road on Customs", "customs", null, "At the bus depot.", NoMarker),
                InstallJammer("near the med lab on Customs", "customs", null, NoMarker)),

            Quest("6b082d8218435408c90b9684", "Reshaping the Market", null, "Reshaping_the_Market", 0,
                new[] { "Opens the flea market for everyone in PvP Season" },
                new TaskObjective
                {
                    Type = "giveItem",
                    Description = "Hand over a full Expeditionary fuel tank or Metal fuel tank",
                    Count = 1,
                    Items = Items(("5d1b371186f774253763a656", "Expeditionary fuel tank"), ("5d1b36a186f7742523398433", "Metal fuel tank")),
                    Conditions = { "Everyone in the season hands these in together: the first goal is 8 million litres. One is enough for the reward." },
                }),
        };

        // The game itself scrambles this one's name.
        quests.Find(q => q.Name.EndsWith("Radio Silence", StringComparison.Ordinal))!.Name = "[EUXWXV Control] Radio Silence";

        // Shooting a UN soldier fails these.
        foreach (var quest in quests.Where(q => q.Id is PeaceBegins or LayTheCable or Rerouting))
        {
            quest.FailsIf.Add("You attack a UNTAR soldier");
            quest.CanRestart = true;
        }

        quests.AddRange(QuestsWithoutSteps.Select(q =>
        {
            var quest = Quest(q.Id, q.Name, null, null, 0, Array.Empty<string>());
            quest.Trader.Name = q.Trader;
            quest.Note = NoSteps;
            return quest;
        }));
        quests.Find(q => q.Name.EndsWith("In and Out", StringComparison.Ordinal))!.Trader.Name = "Skier";
        return quests;
    }

    private static QuestTask Quest(
        string id, string name, string? after, string? wikiPage, int experience, string[] rewards, params TaskObjective[] steps)
    {
        for (var i = 0; i < steps.Length; i++)
        {
            steps[i].Id = $"{id}-{i + 1}";
        }

        var maps = steps.SelectMany(s => s.Maps).DistinctBy(m => m.NormalizedName).ToList();
        return new QuestTask
        {
            Id = id,
            Name = $"[UNTAR Control] {name}",
            NormalizedName = $"untar-control-{name.ToLowerInvariant().Replace(' ', '-').Trim('.', '"')}",
            Trader = new Trader { Name = Peacekeeper },
            Map = maps.Count == 1 && steps.All(s => s.Maps.Count > 0 || s.Type == "giveQuestItem") ? maps[0] : null,
            WikiLink = wikiPage is null ? SeasonPage : $"https://escapefromtarkov.fandom.com/wiki/{wikiPage}",
            TaskRequirements = after is null ? new()
                : new() { new TaskStatusRequirement { Task = new TaskRef { Id = after }, Status = { "complete" } } },
            FactionName = "Any",
            Objectives = steps.ToList(),
            Experience = experience,
            Rewards = rewards.ToList(),
            Note = Source,
        };
    }

    private static TaskObjective Kill(string description, int count, string[] targets, params string[] maps) =>
        On(new TaskObjective { Type = "shoot", Description = description, Count = count, TargetIds = targets.ToList() }, maps);

    private static TaskObjective StashEnergyItem(string where, ObjectiveZone spot, params string[] hints) =>
        Plant($"Stash any energy element item {where} on {MapNames.Display(spot.MapNormalizedName!)}", spot.MapNormalizedName!, Items(EnergyItems), spot, hints);

    private static TaskObjective InstallJammer(string where, string map, ObjectiveZone? spot, params string[] hints) =>
        Plant($"Install a Signal jammer at the GPS-marked location {where}", map, Items(("5ac78a9b86f7741cca0bbd8d", "Signal Jammer")), spot, hints);

    private static TaskObjective Plant(string description, string map, List<Item> items, ObjectiveZone? spot, params string[] hints)
    {
        var step = On(new TaskObjective { Type = "plantItem", Description = description, Count = 1, Items = items, Conditions = hints.ToList() }, map);
        if (spot is not null)
        {
            step.Zones.Add(spot);
        }
        return step;
    }

    // Nearly everything a Scav carries counts, so there's no list of items.
    private static TaskObjective[] FindAndHandOver(string what) => new[]
    {
        new TaskObjective { Type = "findItem", Description = $"Find in raid: {what}", Count = 10, FoundInRaid = true },
        new TaskObjective { Type = "giveItem", Description = $"Hand over the items: {what}", Count = 10, FoundInRaid = true },
    };

    private static TaskObjective WithKey(TaskObjective step, (string Id, string Name) key)
    {
        step.RequiredKeys.Add(Items(key));
        return step;
    }

    private static TaskObjective On(TaskObjective step, params string[] maps)
    {
        step.Maps = maps.Select(m => new GameMap { NormalizedName = m, Name = MapNames.Display(m) }).ToList();
        return step;
    }

    private static List<Item> Items(params (string Id, string Name)[] items) => items.Select(i => new Item { Id = i.Id, Name = i.Name }).ToList();

    private static ObjectiveZone Spot(string map, float x, float y, float z) => new() { MapNormalizedName = map, X = x, Y = y, Z = z };
}
