using System.Text.Json;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// Every item in the game with its prices, by ID. Each mode has its own flea
// market and traders.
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

    public async Task<Dictionary<string, ItemDetails>> LoadAsync(GameMode mode, bool forceRefresh = false, CancellationToken ct = default)
    {
        var items = await LoadModeAsync(mode, forceRefresh, ct);
        if (mode == GameMode.PvpSeason)
        {
            await AddNormalPricesAsync(items, forceRefresh, ct);
        }
        return items;
    }

    // Few items have been seen on the season's flea market (376 of 5780 in
    // December 2026).
    private async Task AddNormalPricesAsync(Dictionary<string, ItemDetails> seasonItems, bool forceRefresh, CancellationToken ct)
    {
        try
        {
            var normalItems = await LoadModeAsync(GameMode.Regular, forceRefresh, ct);
            foreach (var item in seasonItems.Values.Where(i => i.FleaPriceRub is null))
            {
                item.NormalFleaPriceRub = normalItems.GetValueOrDefault(item.Id)?.FleaPriceRub;
            }
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Only extra information.
        }
    }

    private Task<Dictionary<string, ItemDetails>> LoadModeAsync(GameMode mode, bool forceRefresh, CancellationToken ct) =>
        JsonCache.LoadAsync(
            Path.Combine(_appDataFolder, $"items-cache{ModeFiles.Suffix(mode)}.json"),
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
