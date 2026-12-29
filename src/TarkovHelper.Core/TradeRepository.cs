using System.Text.Json;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// Barters and hideout crafts. PvE's are taken from PvP's: tarkov.dev lists the
// same ones apart from prices, which aren't used here.
public class TradeRepository
{
    private const int CacheSchemaVersion = 1;

    private readonly JsonTarkovDevClient _client;
    private readonly string _appDataFolder;

    private class CacheEnvelope
    {
        public int SchemaVersion { get; set; }
        public List<ItemTrade> Data { get; set; } = new();
    }

    public TradeRepository(JsonTarkovDevClient client, string appDataFolder)
    {
        _client = client;
        _appDataFolder = appDataFolder;
        Directory.CreateDirectory(appDataFolder);
    }

    public Task<List<ItemTrade>> LoadAsync(bool forceRefresh = false, CancellationToken ct = default) =>
        JsonCache.LoadAsync(
            Path.Combine(_appDataFolder, "trades-cache.json"),
            forceRefresh,
            async token => JsonSerializer.Serialize(
                new CacheEnvelope { SchemaVersion = CacheSchemaVersion, Data = await _client.GetItemTradesAsync(ct: token) }),
            ParseCache,
            ct);

    private static List<ItemTrade>? ParseCache(string json)
    {
        var envelope = JsonSerializer.Deserialize<CacheEnvelope>(json);
        return envelope?.SchemaVersion == CacheSchemaVersion && envelope.Data.Count > 0 ? envelope.Data : null;
    }
}
