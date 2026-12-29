using System.Text.Json;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

public class SeasonPerk
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string? PictureLink { get; set; }

    // What it does to the points left: a perk that helps costs some, one that
    // makes things harder gives some.
    public int Points { get; set; }

    // Perks that can't be taken along with this one.
    public List<string> NotWith { get; set; } = new();
}

// The PvP season that's on now.
public class Season
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? PictureLink { get; set; }
    public DateTime EndsAt { get; set; } // UTC

    // What's different for everyone, and what each player picks.
    public List<SeasonPerk> Rules { get; set; } = new();
    public List<SeasonPerk> Perks { get; set; } = new();

    // Points start at zero and may not end up below it.
    public int PointsLeft(IReadOnlySet<string> picked) => Perks.Where(p => picked.Contains(p.Id)).Sum(p => p.Points);

    // The picked perk that rules this one out, if any.
    public SeasonPerk? ClashOf(SeasonPerk perk, IReadOnlySet<string> picked) =>
        Perks.Find(p => p.Id != perk.Id && picked.Contains(p.Id) && (p.NotWith.Contains(perk.Id) || perk.NotWith.Contains(p.Id)));
}

public class SeasonRepository
{
    private readonly JsonTarkovDevClient _client;
    private readonly string _appDataFolder;

    public SeasonRepository(JsonTarkovDevClient client, string appDataFolder)
    {
        _client = client;
        _appDataFolder = appDataFolder;
    }

    public Task<Season> LoadAsync(bool forceRefresh = false, CancellationToken ct = default) =>
        JsonCache.LoadAsync(
            Path.Combine(_appDataFolder, "season-cache.json"),
            forceRefresh,
            async token => JsonSerializer.Serialize(await _client.GetSeasonAsync(token)),
            text => JsonSerializer.Deserialize<Season>(text) is { Id.Length: > 0 } season ? season : null,
            ct);
}
