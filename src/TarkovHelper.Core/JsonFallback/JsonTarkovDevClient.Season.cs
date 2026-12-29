using System.Text.Json;
using System.Text.Json.Serialization;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.JsonFallback;

public partial class JsonTarkovDevClient
{
    public async Task<Season> GetSeasonAsync(CancellationToken ct = default)
    {
        var url = $"{BaseUrl}/{PathFor(GameMode.PvpSeason)}/season";
        return ParseSeason(await FetchJsonAsync(url, ct), await FetchTranslationDictionaryAsync($"{url}_en", ct));
    }

    internal static Season ParseSeason(JsonElement root, IReadOnlyDictionary<string, string> translations)
    {
        var dto = root.TryGetProperty("data", out var data) ? data.Deserialize<JsonSeasonDto>(JsonOptions) : null;
        if (dto?.Id is null)
        {
            return new Season();
        }

        string Translate(string? key) => key is null ? string.Empty : translations.GetValueOrDefault(key, string.Empty);
        List<SeasonPerk> ToPerks(List<JsonPerkDto>? perks) => (perks ?? new()).Where(p => p.Id is not null)
            .Select(p => new SeasonPerk
            {
                Id = p.Id!,
                Name = Translate(p.Name),
                Description = Translate(p.Description),
                PictureLink = p.ImageLink,
                Points = p.Points ?? 0,
                NotWith = p.ExclusiveToPerks ?? new(),
            })
            .Where(p => p.Name.Length > 0)
            .ToList();

        return new Season
        {
            Id = dto.Id,
            Name = Translate(dto.Name),
            PictureLink = dto.ImageLink,
            EndsAt = DateTimeOffset.FromUnixTimeMilliseconds(dto.End ?? 0).UtcDateTime,
            Rules = ToPerks(dto.Perks?.Common),
            Perks = ToPerks(dto.Perks?.Personal),
        };
    }

    private class JsonSeasonDto
    {
        [JsonPropertyName("id")]
        public string? Id { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        // Milliseconds since 1970.
        [JsonPropertyName("end")]
        public long? End { get; set; }

        [JsonPropertyName("imageLink")]
        public string? ImageLink { get; set; }

        [JsonPropertyName("perks")]
        public JsonPerksDto? Perks { get; set; }
    }

    private class JsonPerksDto
    {
        [JsonPropertyName("common")]
        public List<JsonPerkDto>? Common { get; set; }

        [JsonPropertyName("personal")]
        public List<JsonPerkDto>? Personal { get; set; }
    }

    private class JsonPerkDto
    {
        [JsonPropertyName("id")]
        public string? Id { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("description")]
        public string? Description { get; set; }

        [JsonPropertyName("points")]
        public int? Points { get; set; }

        [JsonPropertyName("exclusiveToPerks")]
        public List<string>? ExclusiveToPerks { get; set; }

        [JsonPropertyName("imageLink")]
        public string? ImageLink { get; set; }
    }
}
