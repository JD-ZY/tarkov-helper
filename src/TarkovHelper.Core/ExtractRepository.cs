using System.Text.Json;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// Extracts per map (keyed by tarkov.dev's normalizedName), shared by the map
// window and the raid plan. tarkov.dev has the same extracts for PvE and PvP,
// and nothing separate for PvP Season, so there's only one set.
public class ExtractRepository
{
    private const int CacheSchemaVersion = 2;

    private readonly JsonTarkovDevClient _client;
    private readonly string _cacheFilePath;

    private class CacheEnvelope
    {
        public int SchemaVersion { get; set; }
        public Dictionary<string, List<MapExtract>> Maps { get; set; } = new();
    }

    public ExtractRepository(JsonTarkovDevClient client, string appDataFolder)
    {
        _client = client;
        Directory.CreateDirectory(appDataFolder);
        _cacheFilePath = Path.Combine(appDataFolder, "extracts-cache.json");
    }

    public Task<Dictionary<string, List<MapExtract>>> LoadExtractsAsync(bool forceRefresh = false, CancellationToken ct = default) =>
        JsonCache.LoadAsync(
            _cacheFilePath,
            forceRefresh,
            async token => JsonSerializer.Serialize(
                new CacheEnvelope { SchemaVersion = CacheSchemaVersion, Maps = await _client.GetExtractsByMapAsync(ct: token) }),
            ParseCache,
            ct);

    private static Dictionary<string, List<MapExtract>>? ParseCache(string json)
    {
        var envelope = JsonSerializer.Deserialize<CacheEnvelope>(json);
        return envelope?.SchemaVersion == CacheSchemaVersion && envelope.Maps.Count > 0 ? envelope.Maps : null;
    }
}
