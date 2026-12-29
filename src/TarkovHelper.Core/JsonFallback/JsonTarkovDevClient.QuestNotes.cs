using System.Globalization;
using System.Text.Json.Serialization;

namespace TarkovHelper.Core.JsonFallback;

// Puts the parts of a quest that its own text leaves out into words: what a
// weapon has to be built like, which weapons count, and what makes it fail.
public partial class JsonTarkovDevClient
{
    private static List<string> DescribeConditions(
        JsonObjectiveDto objective, Func<string, string> itemName, Func<string, string> shortName)
    {
        var lines = new List<string>();
        if (objective.Type == "buildWeapon")
        {
            var build = objective.BuildAttributes;
            lines.AddRange(new[]
            {
                Limit("Ergonomics", build?.Ergonomics, string.Empty),
                Limit("Recoil", build?.Recoil, string.Empty),
                Limit("Weight", build?.Weight, " kg"),
                Limit("Durability", build?.Durability, string.Empty),
                Limit("Sighting range", build?.EffectiveDistance, " m"),
                Limit("Accuracy", build?.Accuracy, string.Empty),
                Limit("Muzzle velocity", build?.MuzzleVelocity, " m/s"),
                Limit("Rounds in the magazine", build?.MagazineCapacity, string.Empty),
                Limit("Slots wide", build?.Width, string.Empty),
                Limit("Slots high", build?.Height, string.Empty),
            }.OfType<string>());
            lines.AddRange((objective.ContainsCategory ?? new()).Select(c => $"With any {CategoryName(itemName(c))}"));
        }

        var weapons = (objective.UsingWeapon ?? new()).Select(shortName).Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (weapons.Count > 1)
        {
            lines.Add($"These count: {string.Join(", ", weapons)}");
        }

        // Each entry is a set of parts that all have to be on it.
        var parts = (objective.UsingWeaponMods ?? new()).Where(m => m.Count > 0)
            .Select(m => string.Join(" + ", m.Select(itemName))).Distinct().ToList();
        if (parts.Count > 0)
        {
            lines.Add($"With {(parts.Count > 1 ? "one of" : "this")} on the weapon: {string.Join(", ", parts)}");
        }

        return lines;
    }

    private static BuildLimits LimitsOf(JsonObjectiveDto objective)
    {
        var build = objective.BuildAttributes;
        return new BuildLimits
        {
            MinErgonomics = Min(build?.Ergonomics),
            MaxRecoil = Max(build?.Recoil),
            MaxWeightKg = Max(build?.Weight),
            MinMagazine = (int?)Min(build?.MagazineCapacity),
            MaxMagazine = (int?)Max(build?.MagazineCapacity),
            MinSightRange = (int?)Min(build?.EffectiveDistance),
            MinWidth = (int?)Min(build?.Width),
            MaxWidth = (int?)Max(build?.Width),
            MinHeight = (int?)Min(build?.Height),
            MaxHeight = (int?)Max(build?.Height),
            Parts = objective.ContainsAll ?? new(),
            Categories = objective.ContainsCategory ?? new(),
        };

        static double? Min(JsonLimitDto? limit) => limit is { Value: > 0 } && limit.CompareMethod?.StartsWith('<') != true ? limit.Value : null;
        static double? Max(JsonLimitDto? limit) => limit is { Value: > 0 } && limit.CompareMethod?.StartsWith('>') != true ? limit.Value : null;
    }

    // Zero means it isn't asked for.
    private static string? Limit(string name, JsonLimitDto? limit, string unit) => limit is null || limit.Value <= 0 ? null
        : $"{name}: {limit.Value.ToString("0.##", CultureInfo.InvariantCulture)}{unit} " +
            (limit.CompareMethod is "<=" or "<" ? "or less" : limit.CompareMethod is ">=" or ">" ? "or more" : "exactly");

    // The game's name for it is "Silencer", but its parts are all called
    // suppressors.
    private static string CategoryName(string name) => name switch
    {
        "Silencer" => "suppressor",
        "Comb. tact. device" => "laser and light device",
        _ => name.ToLowerInvariant(),
    };

    private static List<string> DescribeFailConditions(
        JsonTaskDto task, Func<string, string> taskName, Func<string, string> itemName)
    {
        return (task.FailConditions ?? new()).Select(c => c.Type switch
        {
            "taskStatus" when c.Task is not null => $"You finish {taskName(c.Task)}",
            "extract" => "You die, leave the raid early or run out of time",
            "useItem" => DescribeForbiddenItems((c.UseAny ?? new()).Select(itemName).ToList()),
            "shoot" => $"You {(c.ShotType == "hit" ? "hit" : "kill")} {DescribeTargets(c.TargetNames ?? new())}",
            "visit" => "You go somewhere the quest tells you to stay away from",
            "plantItem" => "You leave the item in the wrong place",
            _ => null,
        }).OfType<string>().Distinct().ToList();
    }

    private static string DescribeForbiddenItems(List<string> names) => names.Count > 3
        ? $"You use any of {names.Count} items, such as {names[0]}"
        : $"You use {string.Join(" or ", names)}";

    private static string DescribeTargets(List<string> ids)
    {
        var names = ids.Select(id => id switch
        {
            "bossKnight" => "Knight",
            "followerBigPipe" => "Big Pipe",
            "followerBirdEye" => "Birdeye",
            "ExUsec" => "a Rogue",
            "bossBoar" => "Kaban",
            "bossKolontay" => "Kollontay",
            "bossSanitar" => "Sanitar",
            _ => null,
        }).ToList();
        return names.Count is 0 or > 5 || names.Contains(null) ? "someone the quest tells you to leave alone" :
            names.Count == 1 ? names[0]! : $"{string.Join(", ", names.SkipLast(1))} or {names[^1]}";
    }

    private class JsonLimitDto
    {
        [JsonPropertyName("value")]
        public double Value { get; set; }

        [JsonPropertyName("compareMethod")]
        public string? CompareMethod { get; set; }
    }

    private class JsonBuildDto
    {
        [JsonPropertyName("ergonomics")]
        public JsonLimitDto? Ergonomics { get; set; }

        [JsonPropertyName("recoil")]
        public JsonLimitDto? Recoil { get; set; }

        [JsonPropertyName("weight")]
        public JsonLimitDto? Weight { get; set; }

        [JsonPropertyName("durability")]
        public JsonLimitDto? Durability { get; set; }

        [JsonPropertyName("effectiveDistance")]
        public JsonLimitDto? EffectiveDistance { get; set; }

        [JsonPropertyName("accuracy")]
        public JsonLimitDto? Accuracy { get; set; }

        [JsonPropertyName("muzzleVelocity")]
        public JsonLimitDto? MuzzleVelocity { get; set; }

        [JsonPropertyName("magazineCapacity")]
        public JsonLimitDto? MagazineCapacity { get; set; }

        [JsonPropertyName("width")]
        public JsonLimitDto? Width { get; set; }

        [JsonPropertyName("height")]
        public JsonLimitDto? Height { get; set; }
    }

    private class JsonFailConditionDto
    {
        [JsonPropertyName("type")]
        public string? Type { get; set; }

        [JsonPropertyName("task")]
        public string? Task { get; set; }

        [JsonPropertyName("useAny")]
        public List<string>? UseAny { get; set; }

        [JsonPropertyName("shotType")]
        public string? ShotType { get; set; }

        [JsonPropertyName("targetNames")]
        public List<string>? TargetNames { get; set; }
    }
}
