using System.Text.Json;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// Caches hideout station data locally and persists the player's current
// level per station, which is local-only state - EFT has no log event for
// hideout construction (verified: TarkovMonitor's own README documents
// this as a known limitation), so unlike quest status this can never be
// auto-detected and must be set manually.
public class HideoutRepository
{
    // See QuestRepository.CacheSchemaVersion for why this exists: bump
    // whenever HideoutStation's shape changes in a way that adds fields
    // old cached JSON won't have.
    private const int CacheSchemaVersion = 2;

    private readonly JsonTarkovDevClient _client;
    private readonly string _cacheFilePath;
    private readonly string _appDataFolder;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private class CacheEnvelope
    {
        public int SchemaVersion { get; set; }
        public List<HideoutStation> Stations { get; set; } = new();
    }

    public HideoutRepository(JsonTarkovDevClient client, string appDataFolder)
    {
        _client = client;
        Directory.CreateDirectory(appDataFolder);
        _cacheFilePath = Path.Combine(appDataFolder, "hideout-cache.json");
        _appDataFolder = appDataFolder;
        SplitSharedLevels();
    }

    private string LevelsFilePath(GameMode mode) =>
        Path.Combine(_appDataFolder, $"hideout-levels{ModeFiles.Suffix(mode)}.json");

    // One-time upgrade: all three characters used to share one set of
    // levels. There's no telling whose they were, so each starts from a copy.
    // File.Copy keeps the original's timestamp, which lets
    // StartNewCharacter clear a copy that's older than its character.
    private void SplitSharedLevels()
    {
        foreach (var mode in new[] { GameMode.Pve, GameMode.PvpSeason })
        {
            if (File.Exists(LevelsFilePath(mode)))
            {
                continue;
            }

            if (File.Exists(LevelsFilePath(GameMode.Regular)))
            {
                File.Copy(LevelsFilePath(GameMode.Regular), LevelsFilePath(mode));
            }
            else
            {
                File.WriteAllText(LevelsFilePath(mode), "{}");
            }
        }
    }

    // A wipe or new season means an empty hideout. Returns false if the
    // levels were already entered for this character.
    public bool StartNewCharacter(GameMode mode, DateTime createdAt) =>
        ModeFiles.ClearIfOlderThan(LevelsFilePath(mode), createdAt);

    // The station data is the same in every mode; only the levels differ.
    public async Task<List<HideoutStation>> LoadStationsAsync(GameMode mode, bool forceRefresh = false, CancellationToken ct = default)
    {
        var stations = await JsonCache.LoadAsync(
            _cacheFilePath,
            forceRefresh,
            async token => JsonSerializer.Serialize(
                new CacheEnvelope { SchemaVersion = CacheSchemaVersion, Stations = await _client.GetHideoutStationsAsync(ct: token) },
                JsonOptions),
            ParseCache,
            ct);

        ApplyLocalLevels(stations, mode);
        return stations;
    }

    private static List<HideoutStation>? ParseCache(string json)
    {
        var envelope = JsonSerializer.Deserialize<CacheEnvelope>(json);
        return envelope?.SchemaVersion == CacheSchemaVersion && envelope.Stations.Count > 0 ? envelope.Stations : null;
    }

    private void ApplyLocalLevels(List<HideoutStation> stations, GameMode mode)
    {
        var levels = LoadLevels(mode);
        foreach (var station in stations)
        {
            station.CurrentLevel = levels.TryGetValue(station.Id, out var level) ? level : 0;
        }
    }

    private Dictionary<string, int> LoadLevels(GameMode mode)
    {
        if (!File.Exists(LevelsFilePath(mode)))
        {
            return new Dictionary<string, int>();
        }

        try
        {
            var json = File.ReadAllText(LevelsFilePath(mode));
            return JsonSerializer.Deserialize<Dictionary<string, int>>(json) ?? new Dictionary<string, int>();
        }
        catch (JsonException)
        {
            return new Dictionary<string, int>();
        }
    }

    public void SetStationLevel(string stationId, int level, GameMode mode)
    {
        var levels = LoadLevels(mode);
        if (level <= 0)
        {
            levels.Remove(stationId);
        }
        else
        {
            levels[stationId] = level;
        }

        File.WriteAllText(LevelsFilePath(mode), JsonSerializer.Serialize(levels, JsonOptions));
    }
}
