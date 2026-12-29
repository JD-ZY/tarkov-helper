using System.Text.Json;
using System.Text.Json.Serialization;

namespace TarkovHelper.Core;

public enum GearKind
{
    Weapon,
    BodyArmor,
    ArmoredRig,
    Rig,
    Helmet,
    Plate,
    Backpack,
    Headset,
    Medical,
    Stim,
    Food,
    Grenade,
    Case,
}

// The numbers of something the player wears, shoots with or uses, for comparing
// it with the others of its kind. Zero is "none" everywhere.
public class Gear
{
    private static readonly Dictionary<string, string> WeaponTypes = new()
    {
        ["assault-rifle"] = "Assault rifle",
        ["assault-carbine"] = "Carbine",
        ["handgun"] = "Pistol",
        ["revolver-pistol"] = "Pistol",
        ["smg"] = "SMG",
        ["shotgun"] = "Shotgun",
        ["revolver-shotgun"] = "Shotgun",
        ["sniper-rifle"] = "Bolt-action rifle",
        ["marksman-rifle"] = "Marksman rifle",
        ["l-m-g"] = "Machine gun",
        ["s-a-w"] = "Machine gun",
        ["grenade-launcher"] = "Launcher",
        ["revolver-launcher"] = "Launcher",
        ["rocket-launcher"] = "Launcher",
    };

    // The start of tarkov.dev's name for a place armour sits, and ours.
    private static readonly (string Start, string Name)[] Places =
    {
        ("helmet_top", "top"), ("helmet_back", "back"), ("helmet_ears", "ears"), ("helmet_eyes", "eyes"), ("helmet_jaw", "jaw"),
        ("soft_armor_front", "front"), ("front_plate", "front"), ("soft_armor_back", "back"), ("back_plate", "back"),
        ("soft_armor_left", "sides"), ("soft_armor_right", "sides"), ("left_side", "sides"), ("right_side", "sides"),
        ("collar", "neck"), ("shoulder", "arms"), ("groin", "groin"),

        // Masks that are one piece only have these.
        ("collider type parietalhead", "top"), ("collider type backhead", "back"), ("collider type ears", "ears"),
        ("collider type eyes", "eyes"), ("collider type jaw", "jaw"),
    };

    public GearKind Kind { get; set; }
    public double WeightKg { get; set; }

    public int ArmorClass { get; set; }
    public int Durability { get; set; }
    public List<string> Covers { get; set; } = new();
    public string? Material { get; set; }

    // Which headsets go with a helmet, in words.
    public string? Headsets { get; set; }
    public int Capacity { get; set; }

    // In percent, and negative when it's worse.
    public double Speed { get; set; }
    public double Turning { get; set; }
    public double Handling { get; set; }

    // How much further away sounds can be heard, in percent.
    public double Hearing { get; set; }
    public double Distortion { get; set; }

    public string? WeaponType { get; set; }
    public string? Caliber { get; set; }
    public int FireRate { get; set; }
    public bool IsAutomatic { get; set; }
    public int Ergonomics { get; set; }
    public int RecoilUp { get; set; }
    public int RecoilSideways { get; set; }

    // The weapon as traders sell it. By itself it's only a receiver.
    public string? CompleteId { get; set; }

    [JsonIgnore]
    public bool IsWeapon => Kind == GearKind.Weapon;

    // Null for anything that isn't gear.
    internal static Gear? Read(JsonElement item, JsonElement allItems, IReadOnlyDictionary<string, string> categories)
    {
        if (!item.TryGetProperty("properties", out var p) || Text(p, "propertiesType") is not { } type)
        {
            return null;
        }

        var armorClass = (int)Number(p, "class");
        GearKind? kind = type["ItemProperties".Length..] switch
        {
            "Weapon" when Text(p, "defaultPreset") is not null => GearKind.Weapon,
            "Armor" => GearKind.BodyArmor,
            "ChestRig" => armorClass > 0 ? GearKind.ArmoredRig : GearKind.Rig,
            "Helmet" when armorClass > 0 => GearKind.Helmet,
            "ArmorAttachment" when Texts(item, "types").Contains("armorPlate") => GearKind.Plate,
            "Backpack" => GearKind.Backpack,
            "Headphone" => GearKind.Headset,
            "MedKit" or "MedicalItem" or "SurgicalKit" or "Painkiller" => GearKind.Medical,
            "Stim" => GearKind.Stim,
            "FoodDrink" => GearKind.Food,
            "Grenade" => GearKind.Grenade,
            "Container" => GearKind.Case,
            _ => null,
        };
        if (kind is null)
        {
            return null;
        }

        var gear = new Gear
        {
            Kind = kind.Value,
            WeightKg = Number(item, "weight"),
            ArmorClass = armorClass,
            Durability = (int)Number(p, "durability"),
            Material = Text(p, "material"),
            Capacity = (int)Number(p, "capacity"),
            Speed = Percent(Number(p, "speedPenalty")),
            Turning = Percent(Number(p, "turnPenalty")),
            Handling = Percent(Number(p, "ergoPenalty")),
        };

        if (kind == GearKind.Headset)
        {
            gear.Hearing = Percent(Number(p, "distanceModifier") - 1);
            gear.Distortion = Percent(Number(p, "distortion"));
        }
        else if (kind == GearKind.Plate)
        {
            var zones = Texts(p, "zones");
            gear.Covers = new[] { ("front", "_chest"), ("back", "_back"), ("sides", "_side_") }
                .Where(x => zones.Exists(z => z.Contains(x.Item2, StringComparison.OrdinalIgnoreCase)))
                .Select(x => x.Item1).ToList();
        }
        else if (kind == GearKind.Weapon)
        {
            ReadWeapon(gear, p, item, allItems, categories);
        }
        else if (p.TryGetProperty("armorSlots", out var slots) && slots.ValueKind == JsonValueKind.Array)
        {
            var names = slots.EnumerateArray().Select(s => Text(s, "nameId")).OfType<string>().ToList();
            if (names.Count == 0)
            {
                names = Texts(p, "zones");
            }
            gear.Covers = Places.Where(x => names.Exists(n => n.StartsWith(x.Start, StringComparison.OrdinalIgnoreCase))).Select(x => x.Name).Distinct().ToList();
        }
        return gear;
    }

    // "blocksHeadphones" is false for nearly every helmet that does. What counts
    // is which items can't be worn together, and that's only complete when read
    // from both sides. Helmets over the ears still take the two earplugs.
    internal static void FindHeadsets(IReadOnlyDictionary<string, Gear> gear, JsonElement allItems)
    {
        var headsets = gear.Where(g => g.Value.Kind == GearKind.Headset)
            .ToDictionary(g => g.Key, g => Texts(allItems.GetProperty(g.Key), "conflictingItems").ToHashSet());
        foreach (var (id, helmet) in gear.Where(g => g.Value.Kind == GearKind.Helmet))
        {
            var item = allItems.GetProperty(id);
            var conflicts = Texts(item, "conflictingItems").ToHashSet();
            var blocked = headsets.Count(h => conflicts.Contains(h.Key) || h.Value.Contains(id));
            helmet.Headsets = item.TryGetProperty("blocksHeadphones", out var blocks) && blocks.ValueKind == JsonValueKind.True ? "None"
                : blocked == 0 ? "Any"
                : blocked > headsets.Count / 2 ? "Earplugs"
                : "Most";
        }
    }

    private static void ReadWeapon(Gear gear, JsonElement p, JsonElement item, JsonElement allItems, IReadOnlyDictionary<string, string> categories)
    {
        gear.WeaponType = Texts(item, "categories").Select(c => WeaponTypes.GetValueOrDefault(categories.GetValueOrDefault(c, string.Empty))).FirstOrDefault(t => t is not null);
        gear.Caliber = Text(p, "caliber");
        gear.FireRate = (int)Number(p, "fireRate");
        gear.IsAutomatic = Texts(p, "fireModes").Contains("fullauto");

        // What it's like with the parts it's sold with.
        var parts = p;
        if (allItems.TryGetProperty(Text(p, "defaultPreset")!, out var complete) && complete.TryGetProperty("properties", out var completeProperties))
        {
            gear.CompleteId = Text(p, "defaultPreset");
            gear.WeightKg = Number(complete, "weight");
            parts = completeProperties;
        }
        gear.Ergonomics = (int)Number(parts, "ergonomics");
        gear.RecoilUp = (int)Number(parts, "recoilVertical");
        gear.RecoilSideways = (int)Number(parts, "recoilHorizontal");
    }

    private static double Percent(double part) => Math.Round(part * 100, 1);

    private static double Number(JsonElement e, string name) =>
        e.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : 0;

    private static string? Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static List<string> Texts(JsonElement e, string name) =>
        e.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
            : new List<string>();
}
