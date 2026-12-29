using System.Text.Json;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// Where loot containers are, per map. The same in every mode.
public class LootRepository
{
    private const int CacheSchemaVersion = 1;

    private readonly JsonTarkovDevClient _client;
    private readonly string _appDataFolder;

    private class CacheEnvelope
    {
        public int SchemaVersion { get; set; }
        public Dictionary<string, List<LootContainerSpawn>> Data { get; set; } = new();
    }

    public LootRepository(JsonTarkovDevClient client, string appDataFolder)
    {
        _client = client;
        _appDataFolder = appDataFolder;
        Directory.CreateDirectory(appDataFolder);
    }

    public Task<Dictionary<string, List<LootContainerSpawn>>> LoadAsync(bool forceRefresh = false, CancellationToken ct = default) =>
        JsonCache.LoadAsync(
            Path.Combine(_appDataFolder, "loot-cache.json"),
            forceRefresh,
            async token => JsonSerializer.Serialize(
                new CacheEnvelope { SchemaVersion = CacheSchemaVersion, Data = await _client.GetLootContainersByMapAsync(ct: token) }),
            ParseCache,
            ct);

    private static Dictionary<string, List<LootContainerSpawn>>? ParseCache(string json)
    {
        var envelope = JsonSerializer.Deserialize<CacheEnvelope>(json);
        return envelope?.SchemaVersion == CacheSchemaVersion && envelope.Data.Count > 0 ? envelope.Data : null;
    }
}
