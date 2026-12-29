namespace TarkovHelper.Core;

public enum BuildGoal
{
    LowestRecoil,
    Balanced,
    BestErgonomics,
    Cheapest,
}

// What a quest wants a weapon to be like. Null means it doesn't say.
public class BuildLimits
{
    public double? MinErgonomics { get; set; }

    // Up and sideways together.
    public double? MaxRecoil { get; set; }
    public double? MaxWeightKg { get; set; }
    public int? MinMagazine { get; set; }
    public int? MaxMagazine { get; set; }
    public int? MinSightRange { get; set; }
    public int? MinWidth { get; set; }
    public int? MaxWidth { get; set; }
    public int? MinHeight { get; set; }
    public int? MaxHeight { get; set; }

    // IDs of parts, and of kinds of part, that have to be on it.
    public List<string> Parts { get; set; } = new();
    public List<string> Categories { get; set; } = new();
}

public record BuildPart(WeaponPart Part, int Depth);

public record WeaponBuild(WeaponPart Weapon, List<BuildPart> Parts)
{
    public double RecoilChange => Parts.Sum(p => p.Part.Recoil);
    public double Ergonomics => Weapon.Ergonomics + Parts.Sum(p => p.Part.Ergonomics);
    public double RecoilUp => Weapon.Weapon!.RecoilUp * (1 + RecoilChange / 100);
    public double RecoilSideways => Weapon.Weapon!.RecoilSideways * (1 + RecoilChange / 100);
    public double WeightKg => Weapon.WeightKg + Parts.Sum(p => p.Part.WeightKg);
    public int Magazine => Parts.Select(p => p.Part.Magazine).DefaultIfEmpty().Max();
    public int Width => Weapon.Weapon!.Width + Growth(g => g.Left) + Growth(g => g.Right);
    public int Height => Weapon.Weapon!.Height + Growth(g => g.Up) + Growth(g => g.Down);

    private int Growth(Func<PartGrowth, int> side) =>
        Parts.Where(p => p.Part.IsAlwaysBigger).Sum(p => side(p.Part.Growth)) +
        Parts.Where(p => !p.Part.IsAlwaysBigger).Select(p => side(p.Part.Growth)).DefaultIfEmpty().Max();
}

// Finds the best parts for a weapon. The sums are the game's own: they give
// the same numbers as tarkov.dev has for its presets.
public class WeaponBuilder
{
    public const string SilencerCategory = "550aa4cd4bdc2dd8348b456c";

    // Sights and lights are up to the player, so they're left out unless the
    // weapon needs one or a quest wants it.
    private static readonly HashSet<string> SightsAndLights = new()
    {
        "55818add4bdc2d5b648b456f", // assault scope
        "55818ad54bdc2ddc698b4569", // reflex sight
        "55818ac54bdc2d5b648b456e", // iron sight
        "55818ae44bdc2dde698b456c", // scope
        "55818aeb4bdc2ddc698b456a", // night and thermal
        "55818acf4bdc2dde698b456b", // compact reflex sight
        "55818b084bdc2d5b648b4571", // flashlight
        "55818b164bdc2ddc698b456c", // laser and light
        "55818b014bdc2ddc698b456b", // grenade launcher
    };

    private const string MagazineSlot = "mod_magazine";
    private static readonly string[] SkippedSlots = { "mod_scope", "mod_sight", "mod_tactical", "mod_flashlight", "mod_nvg", "mod_launcher" };

    // Far more than any weapon needs.
    private const int MaxRounds = 500;

    private readonly IReadOnlyDictionary<string, WeaponPart> _parts;

    // What can't be on the same weapon as a part, whichever of the two says so.
    private readonly Dictionary<string, HashSet<string>> _conflicts = new();

    public WeaponBuilder(IReadOnlyDictionary<string, WeaponPart> parts)
    {
        _parts = parts;
        foreach (var part in parts.Values)
        {
            foreach (var other in part.Conflicts.Where(o => o != part.Id && parts.ContainsKey(o)))
            {
                ConflictsOf(part.Id).Add(other);
                ConflictsOf(other).Add(part.Id);
            }
        }
    }

    public IEnumerable<WeaponPart> Weapons => _parts.Values.Where(p => p.Weapon is not null);

    // The weapon as it's sold.
    public WeaponBuild? Default(string weaponId) =>
        _parts.TryGetValue(weaponId, out var weapon) && weapon.Weapon is { } bare
            ? new WeaponBuild(weapon, bare.DefaultParts.Where(_parts.ContainsKey).Select(p => new BuildPart(_parts[p], 0)).ToList())
            : null;

    // priceOf gives what a part costs the player, or null if they can't get
    // it. Returns null if a slot that has to be filled can't be, or there's no
    // silencer for this weapon.
    public WeaponBuild? Build(string weaponId, BuildGoal goal, bool isSilenced, Func<string, double?> priceOf) =>
        _parts.TryGetValue(weaponId, out var weapon) && weapon.Weapon is not null
            ? Build(weapon, WeightsFor(goal), isSilenced ? new() { p => p.Category == SilencerCategory } : new(), priceOf)
            : null;

    // A cheap build within a quest's limits, usually the cheapest. If there is
    // none, the one that comes closest: check it with Misses.
    public WeaponBuild? BuildFor(string weaponId, BuildLimits limits, Func<string, double?> priceOf)
    {
        if (!_parts.TryGetValue(weaponId, out var weapon) || weapon.Weapon is null)
        {
            return null;
        }

        // The quest's own parts are needed wherever they come from. What's on
        // the weapon already stays on it, unless that's in the way.
        const double keepingIsWorth = 1000;
        double? Price(string id) => weapon.Weapon.DefaultParts.Contains(id) ? -keepingIsWorth : priceOf(id) ?? (limits.Parts.Contains(id) ? 0 : null);
        var wanted = Wanted(weapon, limits);

        // Only looks at the price to begin with, then minds whatever is over
        // its limit more and more until everything is within it.
        var weights = WeightsFor(BuildGoal.Cheapest);
        WeaponBuild? best = null;
        var isWithin = false;
        Weights? tooCheap = null;
        for (var i = 0; i < 30 && !isWithin; i++)
        {
            if (Build(weapon, weights, wanted, Price) is not { } build)
            {
                return best;
            }

            var misses = Misses(build, limits);
            isWithin = misses.Count == 0;
            if (best is null || misses.Count <= Misses(best, limits).Count)
            {
                best = build;
            }
            if (!isWithin)
            {
                tooCheap = weights;
                weights = weights.Minding(misses);
            }
        }

        // The last step may have been bigger than it had to be.
        for (var i = 0; i < 6 && isWithin && tooCheap is { } low; i++)
        {
            var between = low.HalfwayTo(weights);
            if (Build(weapon, between, wanted, Price) is { } build && Misses(build, limits).Count == 0)
            {
                weights = between;
                if (Cost(build) < Cost(best!))
                {
                    best = build;
                }
            }
            else
            {
                tooCheap = between;
            }
        }
        return best;

        double Cost(WeaponBuild build) => build.Parts.Sum(p => Price(p.Part.Id) ?? 0);
    }

    // Which of the limits a build isn't within, in the words the quest page uses.
    public static List<string> Misses(WeaponBuild build, BuildLimits limits)
    {
        // The game shows whole numbers, but it's not known which way it rounds.
        const double tolerance = 0.001;
        var misses = new List<string>();
        void Check(string name, double value, double? min, double? max)
        {
            if (value < min - tolerance || value > max + tolerance)
            {
                misses.Add(name);
            }
        }

        Check(Weights.Ergonomics, build.Ergonomics, limits.MinErgonomics, null);
        Check(Weights.Recoil, build.RecoilUp + build.RecoilSideways, null, limits.MaxRecoil);
        Check(Weights.Weight, build.WeightKg, null, limits.MaxWeightKg);
        Check("Slots wide", build.Width, limits.MinWidth, limits.MaxWidth);
        Check("Slots high", build.Height, limits.MinHeight, limits.MaxHeight);
        return misses;
    }

    // Each has to be true of at least one part.
    private static List<Func<WeaponPart, bool>> Wanted(WeaponPart weapon, BuildLimits limits)
    {
        var wanted = new List<Func<WeaponPart, bool>>();
        wanted.AddRange(limits.Parts.Distinct().Select(id => (Func<WeaponPart, bool>)(p => p.Id == id)));
        wanted.AddRange(limits.Categories.Distinct().Select(c => (Func<WeaponPart, bool>)(p => p.Category == c)));
        if (limits.MinMagazine is not null || limits.MaxMagazine is not null)
        {
            wanted.Add(p => p.Magazine > 0 && p.Magazine >= (limits.MinMagazine ?? 0) && p.Magazine <= (limits.MaxMagazine ?? int.MaxValue));
        }
        if (limits.MinSightRange > weapon.SightRange)
        {
            wanted.Add(p => p.SightRange >= limits.MinSightRange);
        }
        return wanted;
    }

    private WeaponBuild? Build(WeaponPart weapon, Weights weights, List<Func<WeaponPart, bool>> wanted, Func<string, double?> priceOf)
    {
        // A build only gets worse as parts are left out, so the best ones come
        // first and the first without a conflict is the answer.
        var rounds = new PriorityQueue<(Option Option, HashSet<string> LeftOut), double>();
        var seen = new HashSet<string>();
        void Try(HashSet<string> leftOut)
        {
            if (seen.Add(string.Join(' ', leftOut.Order())) &&
                new Search(_parts, weapon, weights, wanted, id => leftOut.Contains(id) ? null : priceOf(id)).Run() is { } option)
            {
                rounds.Enqueue((option, leftOut), option.Score);
            }
        }

        Try(ConflictsOf(weapon.Id).ToHashSet());
        for (var round = 0; round < MaxRounds && rounds.TryDequeue(out var next, out _); round++)
        {
            var parts = new List<BuildPart>();
            AddParts(next.Option, 0, parts);
            if (FindConflict(parts) is not { } conflict)
            {
                return new WeaponBuild(weapon, parts);
            }

            // Go on with the one, and with the other. Something better with
            // neither of them is possible but unlikely, and looking for that
            // takes seconds: there are dozens of stocks that rule each other out.
            Try(new HashSet<string>(next.LeftOut.Concat(ConflictsOf(conflict.First))));
            Try(new HashSet<string>(next.LeftOut.Concat(ConflictsOf(conflict.Second))));
        }
        return null;
    }

    private HashSet<string> ConflictsOf(string id)
    {
        if (!_conflicts.TryGetValue(id, out var others))
        {
            _conflicts[id] = others = new();
        }
        return others;
    }

    private (string First, string Second)? FindConflict(List<BuildPart> parts)
    {
        var ids = parts.Select(p => p.Part.Id).ToHashSet();
        foreach (var id in ids)
        {
            if (ConflictsOf(id).FirstOrDefault(ids.Contains) is { } other)
            {
                return (id, other);
            }
        }
        return null;
    }

    private static void AddParts(Option option, int depth, List<BuildPart> parts)
    {
        foreach (var child in option.Children.OrderBy(c => c.SlotIndex).Select(c => c.Child))
        {
            parts.Add(new BuildPart(child.Part, depth));
            AddParts(child, depth + 1, parts);
        }
    }

    // How much each thing counts against a part. Lower scores are better.
    private sealed record Weights(double PerRecoil, double PerErgonomics, double PerKg, double PerSlot, double PerRouble)
    {
        public const string Ergonomics = "Ergonomics";
        public const string Recoil = "Recoil";
        public const string Weight = "Weight";

        public double Score(WeaponPart part, double price) =>
            part.Recoil * PerRecoil - part.Ergonomics * PerErgonomics + part.WeightKg * PerKg + price * PerRouble +
            (part.Growth.Left + part.Growth.Right + part.Growth.Up + part.Growth.Down) * PerSlot;

        // The first step is worth about a thousand roubles a point.
        public Weights Minding(List<string> misses) => this with
        {
            PerRecoil = misses.Contains(Recoil) ? Math.Max(1, PerRecoil * 1.7) : PerRecoil,
            PerErgonomics = misses.Contains(Ergonomics) ? Math.Max(1, PerErgonomics * 1.7) : PerErgonomics,
            PerKg = misses.Contains(Weight) ? Math.Max(5, PerKg * 1.7) : PerKg,
            PerSlot = misses.Exists(m => m.StartsWith("Slots", StringComparison.Ordinal)) ? Math.Max(5, PerSlot * 1.7) : PerSlot,
        };

        public Weights HalfwayTo(Weights other) => new(
            (PerRecoil + other.PerRecoil) / 2, (PerErgonomics + other.PerErgonomics) / 2,
            (PerKg + other.PerKg) / 2, (PerSlot + other.PerSlot) / 2, PerRouble);
    }

    // Everything but the goal only decides between parts that are as good.
    private static Weights WeightsFor(BuildGoal goal) => goal switch
    {
        BuildGoal.LowestRecoil => new(1, 0.01, 0, 0, 1e-7),
        BuildGoal.BestErgonomics => new(0.01, 1, 0, 0, 1e-7),
        BuildGoal.Balanced => new(1, 0.5, 0, 0, 1e-7),
        _ => new(0.001, 0.001, 0, 0, 0.001),
    };

    // A part with the best things on it, for one set of the wanted parts.
    private sealed record Option(WeaponPart Part, int Has, double Score, Placed? Last)
    {
        public IEnumerable<Placed> Children
        {
            get
            {
                for (var placed = Last; placed is not null; placed = placed.Before)
                {
                    yield return placed;
                }
            }
        }
    }

    private sealed record Placed(int SlotIndex, Option Child, Placed? Before);

    // One look for the best build without minding conflicts. What goes on a
    // part doesn't depend on where the part is, so each is worked out once:
    // the best for every set of wanted parts that can be on it.
    private sealed class Search
    {
        private readonly IReadOnlyDictionary<string, WeaponPart> _parts;
        private readonly WeaponPart _weapon;
        private readonly Weights _weights;
        private readonly List<Func<WeaponPart, bool>> _wanted;
        private readonly Func<string, double?> _priceOf;
        private readonly Dictionary<string, List<Option>> _known = new();

        public Search(
            IReadOnlyDictionary<string, WeaponPart> parts, WeaponPart weapon, Weights weights,
            List<Func<WeaponPart, bool>> wanted, Func<string, double?> priceOf)
        {
            _parts = parts;
            _weapon = weapon;
            _weights = weights;
            _wanted = wanted;
            _priceOf = priceOf;
        }

        public Option? Run() => Fill(_weapon, 0).Find(o => o.Has == (1 << _wanted.Count) - 1);

        private List<Option> OptionsWith(WeaponPart part, double price)
        {
            if (!_known.TryGetValue(part.Id, out var options))
            {
                // Some mounts fit on each other. One further down adds nothing.
                _known[part.Id] = new();
                _known[part.Id] = options = Fill(part, _weights.Score(part, price));
            }
            return options;
        }

        private List<Option> Fill(WeaponPart part, double score)
        {
            var has = 0;
            for (var i = 0; i < _wanted.Count; i++)
            {
                has |= _wanted[i](part) ? 1 << i : 0;
            }

            var best = new Dictionary<int, Option> { [has] = new(part, has, score, null) };
            for (var i = 0; i < part.Slots.Count; i++)
            {
                var isMagazine = part.Slots[i].Name.StartsWith(MagazineSlot, StringComparison.Ordinal);
                var inSlot = OptionsIn(part.Slots[i], isMagazine);
                if (inSlot.Count == 0 && !part.Slots[i].IsRequired)
                {
                    continue;
                }

                var next = part.Slots[i].IsRequired || isMagazine ? new() : new Dictionary<int, Option>(best);
                foreach (var before in best.Values)
                {
                    foreach (var child in inSlot)
                    {
                        var together = before.Has | child.Has;
                        var total = before.Score + child.Score;
                        if (!next.TryGetValue(together, out var other) || total < other.Score)
                        {
                            next[together] = new(part, together, total, new Placed(i, child, before.Last));
                        }
                    }
                }
                best = next;
            }
            return best.Values.ToList();
        }

        private List<Option> OptionsIn(PartSlot slot, bool isMagazine)
        {
            // Bigger magazines only cost ergonomics, so keep the one it has.
            var own = isMagazine ? slot.Allowed.Find(_weapon.Weapon!.DefaultParts.Contains) : null;
            var isSkipped = !slot.IsRequired && SkippedSlots.Any(s => slot.Name.StartsWith(s, StringComparison.Ordinal));
            var best = new Dictionary<int, Option>();
            foreach (var id in slot.Allowed)
            {
                if (!_parts.TryGetValue(id, out var part) || _priceOf(id) is not { } price)
                {
                    continue;
                }

                foreach (var option in OptionsWith(part, price))
                {
                    // Is it worth having when it isn't one of the wanted parts?
                    var isUseful = option.Has != 0 || slot.IsRequired ||
                        (isMagazine ? own is null || id == own : !isSkipped && !SightsAndLights.Contains(part.Category) && option.Score < 0);
                    if (isUseful && (!best.TryGetValue(option.Has, out var other) || option.Score < other.Score))
                    {
                        best[option.Has] = option;
                    }
                }
            }
            return best.Values.ToList();
        }
    }
}
