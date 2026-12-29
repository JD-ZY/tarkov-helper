using System.Text.Json;
using System.Text.Json.Serialization;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.JsonFallback;

public partial class JsonTarkovDevClient
{
    public async Task<List<TraderInfo>> GetTradersAsync(GameMode mode, CancellationToken ct = default)
    {
        var gameMode = PathFor(mode);
        return ParseTraders(await FetchJsonAsync($"{BaseUrl}/{gameMode}/traders", ct), await FetchTraderNamesAsync(gameMode, ct));
    }

    // In the data's own order, which is the game's.
    internal static List<TraderInfo> ParseTraders(JsonElement root, IReadOnlyDictionary<string, string> traderNames) =>
        !root.TryGetProperty("data", out var data)
            ? new List<TraderInfo>()
            : data.EnumerateObject()
                .Select(t => (Id: t.Name, Dto: t.Value.Deserialize<JsonTraderDto>(JsonOptions)))
                .Where(t => t.Dto is not null)
                .Select(t => new TraderInfo
                {
                    Name = traderNames.GetValueOrDefault(t.Id, t.Id),
                    PictureLink = t.Dto!.ImageLink,
                    Levels = (t.Dto.Levels ?? new List<JsonTraderLevelDto>())
                        .Where(l => l.Level > 0)
                        .Select(l => new TraderLevelInfo
                        {
                            Level = l.Level,
                            PlayerLevel = l.RequiredPlayerLevel,
                            Standing = l.RequiredReputation,
                            Spent = l.RequiredCommerce,
                        })
                        .OrderBy(l => l.Level)
                        .ToList(),
                })
                .Where(t => t.Levels.Count > 1)
                .ToList();

    private class JsonTraderDto
    {
        [JsonPropertyName("imageLink")]
        public string? ImageLink { get; set; }

        [JsonPropertyName("levels")]
        public List<JsonTraderLevelDto>? Levels { get; set; }
    }

    private class JsonTraderLevelDto
    {
        [JsonPropertyName("level")]
        public int Level { get; set; }

        [JsonPropertyName("requiredPlayerLevel")]
        public int RequiredPlayerLevel { get; set; }

        [JsonPropertyName("requiredReputation")]
        public double RequiredReputation { get; set; }

        [JsonPropertyName("requiredCommerce")]
        public long RequiredCommerce { get; set; }
    }
}
