using System.Globalization;
using System.Text.Json;

namespace TarkovHelper.Core;

// What an item does, in plain words, from tarkov.dev's "properties": what a
// round goes through, what armour stops, what a medkit heals...
public static class ItemStats
{
    private static readonly Dictionary<string, string> Problems = new()
    {
        ["LightBleeding"] = "light bleeding",
        ["HeavyBleeding"] = "heavy bleeding",
        ["Pain"] = "pain",
        ["Contusion"] = "contusion",
        ["Fracture"] = "fractures",
        ["LostLimb"] = "destroyed limbs",
        ["Intoxication"] = "intoxication",
    };

    // The effects that have a number, and what it counts.
    private static readonly Dictionary<string, string> Effects = new()
    {
        ["HealthRate"] = "health a second",
        ["EnergyRate"] = "energy a second",
        ["HydrationRate"] = "hydration a second",
        ["StaminaRate"] = "stamina a second",
        ["MaxStamina"] = "maximum stamina",
        ["WeightLimit"] = "carrying weight",
        ["BodyTemperature"] = "body temperature",
        ["DamageModifier"] = "damage taken",
    };

    private static readonly Dictionary<string, string> PlainEffects = new()
    {
        ["HandsTremor"] = "shaking hands",
        ["QuantumTunnelling"] = "tunnel vision",
        ["Removeallbloodlosses"] = "stops all bleeding",
        ["Antidote"] = "cures poison",
        ["Pain"] = "pain",
    };

    public static List<string> Describe(JsonElement properties)
    {
        if (Text(properties, "propertiesType") is not { } type)
        {
            return new List<string>();
        }

        var lines = type["ItemProperties".Length..] switch
        {
            "Ammo" => DescribeAmmo(properties),
            "Weapon" or "Preset" => DescribeWeapon(properties),
            "Armor" or "ChestRig" or "Helmet" or "ArmorAttachment" or "Glasses" => DescribeArmor(properties).Append(Capacity(properties)),
            "Backpack" or "Container" => new[] { Capacity(properties) },
            "Magazine" => new[] { $"Holds {Number(properties, "capacity")} rounds", Handling(properties) },
            "WeaponMod" or "Barrel" => new[] { Handling(properties) },
            "Scope" => new[] { Zoom(properties), Handling(properties) },
            "Key" => new[] { Number(properties, "uses") switch { 0 => null, 1 => "Works once", var uses => $"Works {uses} times" } },
            "Grenade" => new[]
            {
                $"Goes off after {Number(properties, "fuse")} s",
                Number(properties, "maxExplosionDistance") > 0 ? $"Blast reaches {Number(properties, "maxExplosionDistance")} m, with {Number(properties, "fragments")} fragments" : null,
            },
            "FoodDrink" => new[] { Join(Signed(properties, "energy", "energy"), Signed(properties, "hydration", "hydration")) }.Concat(StimEffects(properties)),
            "MedKit" => new[] { $"Heals {Number(properties, "hitpoints")} in total, up to {Number(properties, "maxHealPerUse")} at a time", Treats(properties), BleedingCost(properties), UseTime(properties) },
            "MedicalItem" or "SurgicalKit" => new[] { Treats(properties), Uses(properties), UseTime(properties) },
            "Painkiller" => new[] { $"Stops pain for {Duration(Number(properties, "painkillerDuration"))}", Treats(properties, except: "Pain"), Uses(properties), Join(Signed(properties, "energyImpact", "energy"), Signed(properties, "hydrationImpact", "hydration")) },
            "Stim" => new[] { Treats(properties) }.Concat(StimEffects(properties)),
            _ => Array.Empty<string?>(),
        };
        return lines.OfType<string>().Where(l => l.Length > 0).ToList();
    }

    private static IEnumerable<string?> DescribeAmmo(JsonElement p)
    {
        var penetration = (int)Number(p, "penetrationPower");
        var pellets = Number(p, "projectileCount");
        yield return $"Damage {(pellets > 1 ? $"{pellets} x " : string.Empty)}{Number(p, "damage")}, penetration {penetration}";
        yield return AmmoGuide.Describe(penetration);
    }

    private static IEnumerable<string?> DescribeWeapon(JsonElement p)
    {
        yield return Join(
            Text(p, "caliber") is { } caliber ? Calibers.NameOf(caliber) : null,
            Number(p, "fireRate") is > 0 and var rate ? $"{rate} rounds a minute" : null);
        yield return $"Ergonomics {Number(p, "ergonomics")}, recoil {Number(p, "recoilVertical")} up and {Number(p, "recoilHorizontal")} sideways";
    }

    private static IEnumerable<string?> DescribeArmor(JsonElement p)
    {
        var armorClass = (int)Number(p, "class");
        if (armorClass == 0)
        {
            yield break;
        }

        // The class of a plate carrier is that of the plates sold with it.
        var slots = p.TryGetProperty("armorSlots", out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().ToList() : new List<JsonElement>();
        var soft = slots.Select(s => (int)Number(s, "class")).DefaultIfEmpty().Max();
        var hasPlates = slots.Exists(s => Text(s, "nameId") is { } name && name.EndsWith("_plate", StringComparison.OrdinalIgnoreCase));
        yield return hasPlates && soft > 0 && soft != armorClass
            ? $"Class {armorClass} with the plates it comes with, class {soft} around them"
            : $"Armour class {armorClass}" + (hasPlates ? " with the plates it comes with" : string.Empty);
        yield return $"Rounds with penetration {armorClass * 10} or more usually go through";
        yield return Join($"Durability {Number(p, "durability")}", Penalty(p, "speedPenalty", "speed"), Penalty(p, "turnPenalty", "turning"), Penalty(p, "ergoPenalty", "ergonomics"));
    }

    private static string? Penalty(JsonElement p, string name, string what) =>
        Number(p, name) is not 0 and var value ? $"{Signed(value * 100)}% {what}" : null;

    private static string? Capacity(JsonElement p) => Number(p, "capacity") is > 0 and var capacity ? $"Holds {capacity} squares" : null;

    private static string? Handling(JsonElement p)
    {
        var recoil = Number(p, "recoilModifier") * 100;
        return Join(Signed(p, "ergonomics", "ergonomics"), recoil != 0 ? $"{Signed(recoil)}% recoil" : null);
    }

    private static string? Zoom(JsonElement p)
    {
        var levels = p.TryGetProperty("zoomLevels", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(l => l.ValueKind == JsonValueKind.Array).SelectMany(l => l.EnumerateArray()).Select(l => l.GetDecimal()).Distinct().Order().ToList()
            : new List<decimal>();
        return levels.Count == 0 ? null : $"Zoom {string.Join(", ", levels.Select(l => $"{Plain(l)}x"))}";
    }

    private static string? Treats(JsonElement p, string? except = null)
    {
        var cures = p.TryGetProperty("cures", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Select(c => c.GetString()).OfType<string>().Where(c => c != except).Select(c => Problems.GetValueOrDefault(c, c.ToLowerInvariant())).ToList()
            : new List<string>();
        return cures.Count == 0 ? null : $"Treats {string.Join(", ", cures)}";
    }

    private static string? BleedingCost(JsonElement p) =>
        (Number(p, "hpCostLightBleeding"), Number(p, "hpCostHeavyBleeding")) switch
        {
            (0, 0) => null,
            (var light, 0) => $"Stopping light bleeding uses {light} of it",
            (0, var heavy) => $"Stopping heavy bleeding uses {heavy} of it",
            var (light, heavy) => $"Stopping light bleeding uses {light} of it, heavy bleeding {heavy}",
        };

    private static string? Uses(JsonElement p) => Number(p, "uses") switch { 0 => null, 1 => "One use", var uses => $"{uses} uses" };

    private static string? UseTime(JsonElement p) => Number(p, "useTime") is > 0 and var seconds ? $"Takes {seconds} s to use" : null;

    private static IEnumerable<string?> StimEffects(JsonElement p)
    {
        if (!p.TryGetProperty("stimEffects", out var list) || list.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        // One line for everything that happens at the same time.
        foreach (var same in list.EnumerateArray().GroupBy(e => (Delay: Number(e, "delay"), Duration: Number(e, "duration"))))
        {
            var effects = same.Select(DescribeEffect).OfType<string>().ToList();
            if (effects.Count > 0)
            {
                var when = same.Key.Delay > 1 ? $"After {Duration(same.Key.Delay)}, for" : "For";
                yield return $"{when} {Duration(same.Key.Duration)}: {string.Join(", ", effects)}";
            }
        }
    }

    private static string? DescribeEffect(JsonElement effect)
    {
        var type = Text(effect, "type") ?? string.Empty;
        var value = Number(effect, "value");
        var number = IsTrue(effect, "percent") ? $"{Signed(value * 100)}%" : Signed(value);
        return type == "Skill" ? $"{number} {SpacedOut(Text(effect, "skill") ?? "skill")}"
            : Effects.GetValueOrDefault(type) is { } what ? $"{number} {what}"
            : PlainEffects.GetValueOrDefault(type);
    }

    // "StressResistance" -> "Stress Resistance".
    private static string SpacedOut(string name) => string.Concat(name.Select((c, i) => i > 0 && char.IsUpper(c) ? $" {c}" : $"{c}"));

    private static string Duration(decimal seconds) => seconds < 120 ? $"{Plain(seconds)} s" : $"{Plain(Math.Round(seconds / 60, 1))} min";

    private static string? Join(params string?[] parts) =>
        string.Join(", ", parts.Where(p => !string.IsNullOrEmpty(p))) is { Length: > 0 } text ? text : null;

    private static string? Signed(JsonElement p, string name, string what) => Number(p, name) is not 0 and var value ? $"{Signed(value)} {what}" : null;

    private static string Signed(decimal value) => (value > 0 ? "+" : string.Empty) + Plain(Math.Round(value, 1));

    // Without the zeros a decimal keeps ("17.0").
    private static string Plain(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static bool IsTrue(JsonElement p, string name) => p.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    // 0 if it's missing: tarkov.dev leaves numbers out now and then.
    private static decimal Number(JsonElement p, string name) =>
        p.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number) ? number : 0;

    private static string? Text(JsonElement p, string name) =>
        p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
