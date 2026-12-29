using System.Text.Json;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// Where loot containers and loose items are, per map. The same in every mode.
public class LootRepository
{
    private const int CacheSchemaVersion = 1;

    private readonly JsonTarkovDevClient _client;
    private readonly string _appDataFolder;

    private class CacheEnvelope<T>
    {
        public int SchemaVersion { get; set; }
        public Dictionary<string, List<T>> Data { get; set; } = new();
    }

    public LootRepository(JsonTarkovDevClient client, string appDataFolder)
    {
        _client = client;
        _appDataFolder = appDataFolder;
        Directory.CreateDirectory(appDataFolder);
    }

    public Task<Dictionary<string, List<LootContainerSpawn>>> LoadAsync(bool forceRefresh = false, CancellationToken ct = default) =>
        LoadAsync("loot-cache.json", token => _client.GetLootContainersByMapAsync(ct: token), forceRefresh, ct);

    public async Task<LooseLoot> LoadLooseAsync(bool forceRefresh = false, CancellationToken ct = default) =>
        new(await LoadAsync("loose-loot-cache.json", _client.GetLooseLootByMapAsync, forceRefresh, ct));

    private Task<Dictionary<string, List<T>>> LoadAsync<T>(
        string fileName, Func<CancellationToken, Task<Dictionary<string, List<T>>>> fetch, bool forceRefresh, CancellationToken ct) =>
        JsonCache.LoadAsync(
            Path.Combine(_appDataFolder, fileName),
            forceRefresh,
            async token => JsonSerializer.Serialize(new CacheEnvelope<T> { SchemaVersion = CacheSchemaVersion, Data = await fetch(token) }),
            ParseCache<T>,
            ct);

    private static Dictionary<string, List<T>>? ParseCache<T>(string json)
    {
        var envelope = JsonSerializer.Deserialize<CacheEnvelope<T>>(json);
        return envelope?.SchemaVersion == CacheSchemaVersion && envelope.Data.Count > 0 ? envelope.Data : null;
    }
}
