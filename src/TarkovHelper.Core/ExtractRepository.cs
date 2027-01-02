using System.Text.Json;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// Extracts per map (keyed by tarkov.dev's normalizedName), shared by the map
// window and the raid plan. Each mode has its own file: PvP Season's UN car
// extracts cost euros, for one.
public class ExtractRepository
{
    private const int CacheSchemaVersion = 4;

    private readonly JsonTarkovDevClient _client;
    private readonly string _appDataFolder;

    private class CacheEnvelope
    {
        public int SchemaVersion { get; set; }
        public Dictionary<string, List<MapExtract>> Maps { get; set; } = new();
    }

    public ExtractRepository(JsonTarkovDevClient client, string appDataFolder)
    {
        _client = client;
        Directory.CreateDirectory(appDataFolder);
        _appDataFolder = appDataFolder;
    }

    public async Task<Dictionary<string, List<MapExtract>>> LoadExtractsAsync(GameMode mode, bool forceRefresh = false, CancellationToken ct = default)
    {
        var extracts = await JsonCache.LoadAsync(
            Path.Combine(_appDataFolder, $"extracts-cache{ModeFiles.Suffix(mode)}.json"),
            forceRefresh,
            async token => JsonSerializer.Serialize(
                new CacheEnvelope { SchemaVersion = CacheSchemaVersion, Maps = await _client.GetExtractsByMapAsync(mode, token) }),
            ParseCache,
            ct);
        if (UntarSeason.IsOn(mode, DateTime.UtcNow))
        {
            UntarSeason.ApplyTo(extracts);
        }
        return extracts;
    }

    private static Dictionary<string, List<MapExtract>>? ParseCache(string json)
    {
        var envelope = JsonSerializer.Deserialize<CacheEnvelope>(json);
        return envelope?.SchemaVersion == CacheSchemaVersion && envelope.Maps.Count > 0 ? envelope.Maps : null;
    }
}
