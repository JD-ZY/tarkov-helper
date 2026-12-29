using System.Text.Json;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// What it takes to get to one of a trader's loyalty levels.
public class TraderLevelInfo
{
    public int Level { get; set; }
    public int PlayerLevel { get; set; }
    public double Standing { get; set; }

    // Money spent with them, in their own currency. Zero since patch 1.0.
    public long Spent { get; set; }
}

public class TraderInfo
{
    public string Name { get; set; } = string.Empty;
    public string? PictureLink { get; set; }
    public List<TraderLevelInfo> Levels { get; set; } = new();
}

// The traders with loyalty levels to work through.
public class TraderRepository
{
    private readonly JsonTarkovDevClient _client;
    private readonly string _appDataFolder;

    public TraderRepository(JsonTarkovDevClient client, string appDataFolder)
    {
        _client = client;
        _appDataFolder = appDataFolder;
    }

    public Task<List<TraderInfo>> LoadAsync(GameMode mode, bool forceRefresh = false, CancellationToken ct = default) =>
        JsonCache.LoadAsync(
            Path.Combine(_appDataFolder, $"traders-cache{ModeFiles.Suffix(mode)}.json"),
            forceRefresh,
            async token => JsonSerializer.Serialize(await _client.GetTradersAsync(mode, token)),
            text => JsonSerializer.Deserialize<List<TraderInfo>>(text) is { Count: > 0 } traders ? traders : null,
            ct);
}
