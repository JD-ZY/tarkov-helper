using System.Text.Json;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

public class PartSlot
{
    // The game's name for it, e.g. "mod_muzzle".
    public string Name { get; set; } = string.Empty;

    // The weapon doesn't work without something in it.
    public bool IsRequired { get; set; }
    public List<string> Allowed { get; set; } = new();
}

// A part of a weapon, or the bare weapon itself.
public class WeaponPart
{
    public string Id { get; set; } = string.Empty;

    // What it does to the weapon's recoil, in percent. They add up.
    public double Recoil { get; set; }
    public double Ergonomics { get; set; }
    public double WeightKg { get; set; }

    // The game's ID for the kind of part it is.
    public string Category { get; set; } = string.Empty;
    public int Magazine { get; set; }
    public int SightRange { get; set; }

    // Slots it makes the weapon wider and higher. Of the parts that aren't
    // IsAlwaysBigger, only the biggest in each direction counts.
    public PartGrowth Growth { get; set; } = new();
    public bool IsAlwaysBigger { get; set; }
    public List<PartSlot> Slots { get; set; } = new();

    // Can't be on the same weapon. Often only one of the two says so.
    public List<string> Conflicts { get; set; } = new();
    public BareWeapon? Weapon { get; set; }
}

public class PartGrowth
{
    public int Left { get; set; }
    public int Right { get; set; }
    public int Up { get; set; }
    public int Down { get; set; }
}

public class BareWeapon
{
    public int Width { get; set; }
    public int Height { get; set; }
    public double RecoilUp { get; set; }
    public double RecoilSideways { get; set; }

    // What it's sold with.
    public List<string> DefaultParts { get; set; } = new();
}

// Which parts fit where. Only loaded once the player looks at builds.
public class WeaponPartRepository
{
    private const int CacheSchemaVersion = 1;

    private readonly JsonTarkovDevClient _client;
    private readonly string _appDataFolder;

    private class CacheEnvelope
    {
        public int SchemaVersion { get; set; }
        public List<WeaponPart> Data { get; set; } = new();
    }

    public WeaponPartRepository(JsonTarkovDevClient client, string appDataFolder)
    {
        _client = client;
        _appDataFolder = appDataFolder;
    }

    public async Task<Dictionary<string, WeaponPart>> LoadAsync(GameMode mode, bool forceRefresh = false, CancellationToken ct = default) =>
        (await JsonCache.LoadAsync(
            Path.Combine(_appDataFolder, $"weapon-parts-cache{ModeFiles.Suffix(mode)}.json"),
            forceRefresh,
            async token => JsonSerializer.Serialize(
                new CacheEnvelope { SchemaVersion = CacheSchemaVersion, Data = await _client.GetWeaponPartsAsync(mode, token) }),
            ParseCache,
            ct)).ToDictionary(p => p.Id);

    private static List<WeaponPart>? ParseCache(string json)
    {
        var envelope = JsonSerializer.Deserialize<CacheEnvelope>(json);
        return envelope?.SchemaVersion == CacheSchemaVersion && envelope.Data.Count > 0 ? envelope.Data : null;
    }
}
