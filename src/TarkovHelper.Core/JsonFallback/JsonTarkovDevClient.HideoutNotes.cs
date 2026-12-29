using System.Globalization;
using System.Text.Json.Serialization;

namespace TarkovHelper.Core.JsonFallback;

// What a hideout level is good for, in words.
public partial class JsonTarkovDevClient
{
    private static string? DescribeBonus(JsonBonusDto bonus, Func<string, string> translate, Func<string, string> itemName)
    {
        var name = bonus.Name is not null ? translate(bonus.Name) : null;
        return bonus.Type switch
        {
            "StashSize" => $"A stash of {bonus.Value:0} slots",
            "AdditionalSlots" => $"{bonus.Value:0} more {(bonus.Value == 1 ? "slot" : "slots")}" +
                (bonus.SlotItems is { Count: > 0 and <= 2 } items ? $" for {string.Join(" or ", items.Select(itemName))}" : string.Empty),
            "UnlockWeaponModification" or "UnlockArmorRepair" or "UnlockWeaponRepair" => name,
            _ when bonus.Value == 0 || name is null => null,

            // The data doesn't say per how long, so leave the number out.
            "HealthRegeneration" => $"Health comes back {Speed(bonus)} between raids",
            "EnergyRegeneration" => $"Energy comes back {Speed(bonus)} between raids",
            "HydrationRegeneration" => $"Hydration comes back {Speed(bonus)} between raids",
            "MaximumEnergyReserve" => $"{bonus.Value:+0;-0} maximum energy",
            "RepairArmorBonus" => $"Repairing armour with a kit costs {Percent(bonus)} less",
            "RepairWeaponBonus" => $"Repairing weapons with a kit costs {Percent(bonus)} less",
            "DebuffEndDelay" => $"Negative effects wear off {Percent(bonus)} sooner",
            _ => $"{name}: {(bonus.Value > 0 ? "+" : "-")}{Percent(bonus)}",
        };
    }

    private static string Percent(JsonBonusDto bonus) =>
        (Math.Abs(bonus.Value) * 100).ToString("0.#", CultureInfo.InvariantCulture) + "%";

    private static string Speed(JsonBonusDto bonus) => bonus.Value > 0 ? "faster" : "slower";

    // "HideoutManagement" -> "Hideout Management"
    private static string SkillName(string skill) =>
        string.Concat(skill.Select((c, i) => i > 0 && char.IsUpper(c) && char.IsLower(skill[i - 1]) ? $" {c}" : c.ToString()));

    private class JsonBonusDto
    {
        [JsonPropertyName("type")]
        public string? Type { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("value")]
        public double Value { get; set; }

        [JsonPropertyName("slotItems")]
        public List<string>? SlotItems { get; set; }
    }

    private class JsonSkillRequirementDto
    {
        [JsonPropertyName("skill")]
        public string? Skill { get; set; }

        [JsonPropertyName("level")]
        public int Level { get; set; }
    }
}
