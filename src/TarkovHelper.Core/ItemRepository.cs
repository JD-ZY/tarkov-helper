using System.Text.Json;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// Every item in the game with its prices, by ID. PvE has its own flea market
// and so its own file; PvP Season shares PvP's.
public class ItemRepository
{
    private const int CacheSchemaVersion = 1;

    // Prices move faster than anything else tarkov.dev has.
    private static readonly TimeSpan MaxPriceAge = TimeSpan.FromHours(3);

    private readonly JsonTarkovDevClient _client;
    private readonly string _appDataFolder;

    private class CacheEnvelope
    {
        public int SchemaVersion { get; set; }
        public Dictionary<string, ItemDetails> Data { get; set; } = new();
    }

    public ItemRepository(JsonTarkovDevClient client, string appDataFolder)
    {
        _client = client;
        _appDataFolder = appDataFolder;
        Directory.CreateDirectory(appDataFolder);
    }

    public Task<Dictionary<string, ItemDetails>> LoadAsync(GameMode mode, bool forceRefresh = false, CancellationToken ct = default) =>
        JsonCache.LoadAsync(
            Path.Combine(_appDataFolder, mode == GameMode.Pve ? "items-cache-pve.json" : "items-cache.json"),
            forceRefresh,
            async token => JsonSerializer.Serialize(
                new CacheEnvelope { SchemaVersion = CacheSchemaVersion, Data = await _client.GetItemDetailsAsync(mode, token) }),
            ParseCache,
            ct,
            MaxPriceAge);

    private static Dictionary<string, ItemDetails>? ParseCache(string json)
    {
        var envelope = JsonSerializer.Deserialize<CacheEnvelope>(json);
        return envelope?.SchemaVersion == CacheSchemaVersion && envelope.Data.Count > 0 ? envelope.Data : null;
    }
}
