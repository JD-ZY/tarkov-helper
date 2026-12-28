using System.Text.Json;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// Raid length, danger zones and bosses per map. Keyed by tarkov.dev's own
// normalizedName, variants included: night Factory has different bosses and a
// different raid length from day Factory (see MapNameResolver.ToVariantName).
// Boss chances differ in PvE, so that has its own file.
public class MapDetailsRepository
{
    private const int CacheSchemaVersion = 1;

    private readonly JsonTarkovDevClient _client;
    private readonly string _appDataFolder;

    private class CacheEnvelope
    {
        public int SchemaVersion { get; set; }
        public Dictionary<string, MapDetails> Maps { get; set; } = new();
    }

    public MapDetailsRepository(JsonTarkovDevClient client, string appDataFolder)
    {
        _client = client;
        _appDataFolder = appDataFolder;
        Directory.CreateDirectory(appDataFolder);
    }

    public Task<Dictionary<string, MapDetails>> LoadAsync(GameMode mode, bool forceRefresh = false, CancellationToken ct = default) =>
        JsonCache.LoadAsync(
            Path.Combine(_appDataFolder, mode == GameMode.Pve ? "map-details-cache-pve.json" : "map-details-cache.json"),
            forceRefresh,
            async token => JsonSerializer.Serialize(
                new CacheEnvelope { SchemaVersion = CacheSchemaVersion, Maps = await _client.GetMapDetailsAsync(mode, token) }),
            ParseCache,
            ct);

    private static Dictionary<string, MapDetails>? ParseCache(string json)
    {
        var envelope = JsonSerializer.Deserialize<CacheEnvelope>(json);
        return envelope?.SchemaVersion == CacheSchemaVersion && envelope.Maps.Count > 0 ? envelope.Maps : null;
    }
}
