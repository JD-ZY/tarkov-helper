using System.Text.Json;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// Caches ammo ballistic/purchase data locally, same disk-cache-with-schema-
// version pattern as QuestRepository/HideoutRepository - avoids refetching
// ~200+ ammo entries from tarkov.dev on every launch, and survives brief API
// outages by falling back to the last successfully cached data instead of
// showing an empty chart.
public class AmmoRepository
{
    // Bump whenever Ammo/AmmoTraderOffer's shape changes in a way that adds
    // fields old cached JSON won't have - see QuestRepository.CacheSchemaVersion
    // for the full rationale (System.Text.Json silently defaults missing
    // fields rather than erroring, so a stale cache doesn't fail, it just
    // quietly omits the new data).
    private const int CacheSchemaVersion = 1;

    private readonly JsonTarkovDevClient _client;
    private readonly string _cacheFilePath;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private class CacheEnvelope
    {
        public int SchemaVersion { get; set; }
        public List<Ammo> Ammo { get; set; } = new();
    }

    public AmmoRepository(JsonTarkovDevClient client, string appDataFolder)
    {
        _client = client;
        Directory.CreateDirectory(appDataFolder);
        _cacheFilePath = Path.Combine(appDataFolder, "ammo-cache.json");
    }

    public Task<List<Ammo>> LoadAmmoAsync(bool forceRefresh = false, CancellationToken ct = default) =>
        JsonCache.LoadAsync(
            _cacheFilePath,
            forceRefresh,
            async token => JsonSerializer.Serialize(
                new CacheEnvelope { SchemaVersion = CacheSchemaVersion, Ammo = await _client.GetAmmoAsync(ct: token) },
                JsonOptions),
            ParseCache,
            ct);

    private static List<Ammo>? ParseCache(string json)
    {
        var envelope = JsonSerializer.Deserialize<CacheEnvelope>(json);
        return envelope?.SchemaVersion == CacheSchemaVersion && envelope.Ammo.Count > 0 ? envelope.Ammo : null;
    }
}
