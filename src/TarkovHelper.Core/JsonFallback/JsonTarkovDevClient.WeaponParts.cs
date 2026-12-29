using System.Text.Json;
using System.Text.Json.Serialization;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.JsonFallback;

public partial class JsonTarkovDevClient
{
    public async Task<List<WeaponPart>> GetWeaponPartsAsync(GameMode mode, CancellationToken ct = default) =>
        ParseWeaponParts(await FetchJsonAsync($"{BaseUrl}/{PathFor(mode)}/items", ct));

    // Every weapon, and everything that fits on one directly or on another part.
    internal static List<WeaponPart> ParseWeaponParts(JsonElement root)
    {
        if (!root.TryGetProperty("data", out var data) || !data.TryGetProperty("items", out var items))
        {
            return new List<WeaponPart>();
        }

        var dtos = new Dictionary<string, JsonPartDto>();
        foreach (var item in items.EnumerateObject())
        {
            if (item.Value.Deserialize<JsonPartDto>(JsonOptions) is { } dto)
            {
                dtos[item.Name] = dto;
            }
        }

        var result = new Dictionary<string, WeaponPart>();
        var toDo = new Queue<string>(dtos.Where(i => i.Value.Properties?.Type == "ItemPropertiesWeapon").Select(i => i.Key));
        while (toDo.TryDequeue(out var id))
        {
            if (result.ContainsKey(id) || !dtos.TryGetValue(id, out var dto))
            {
                continue;
            }

            var isWeapon = dto.Properties?.Type == "ItemPropertiesWeapon";
            var part = result[id] = new WeaponPart
            {
                Id = id,
                Recoil = dto.Recoil,
                Ergonomics = isWeapon ? dto.Properties!.Ergonomics : dto.Ergonomics,
                WeightKg = dto.Weight,
                Category = dto.Categories?.FirstOrDefault() ?? string.Empty,
                Magazine = dto.Properties?.Capacity ?? 0,
                SightRange = dto.Properties?.SightRange ?? 0,
                Growth = dto.Properties?.Growth ?? new(),
                IsAlwaysBigger = dto.Properties?.IsAlwaysBigger ?? false,
                Conflicts = dto.Conflicts ?? new(),
                Slots = (dto.Properties?.Slots ?? new())
                    .Select(s => new PartSlot { Name = s.Name ?? string.Empty, IsRequired = s.IsRequired, Allowed = s.Filters?.Allowed ?? new() })
                    .Where(s => s.Allowed.Count > 0)
                    .ToList(),
                Weapon = !isWeapon ? null : new BareWeapon
                {
                    Width = dto.Width,
                    Height = dto.Height,
                    RecoilUp = dto.Properties!.RecoilUp,
                    RecoilSideways = dto.Properties.RecoilSideways,
                    DefaultParts = dto.Properties.DefaultPreset is { } preset && dtos.TryGetValue(preset, out var complete)
                        ? (complete.Contains ?? new()).SelectMany(c => Enumerable.Repeat(c.Item, Math.Max(1, c.Count))).OfType<string>().Where(c => c != id).ToList()
                        : new(),
                },
            };
            part.Slots.SelectMany(s => s.Allowed).ToList().ForEach(toDo.Enqueue);
        }
        return result.Values.ToList();
    }

    private class JsonPartDto
    {
        [JsonPropertyName("weight")]
        public double Weight { get; set; }

        [JsonPropertyName("width")]
        public int Width { get; set; }

        [JsonPropertyName("height")]
        public int Height { get; set; }

        [JsonPropertyName("recoilModifier")]
        public double Recoil { get; set; }

        [JsonPropertyName("ergonomicsModifier")]
        public double Ergonomics { get; set; }

        [JsonPropertyName("categories")]
        public List<string>? Categories { get; set; }

        [JsonPropertyName("conflictingItems")]
        public List<string>? Conflicts { get; set; }

        [JsonPropertyName("containsItems")]
        public List<JsonContainedPartDto>? Contains { get; set; }

        [JsonPropertyName("properties")]
        public JsonPartPropertiesDto? Properties { get; set; }
    }

    private class JsonContainedPartDto
    {
        [JsonPropertyName("item")]
        public string? Item { get; set; }

        [JsonPropertyName("count")]
        public int Count { get; set; }
    }

    private class JsonPartPropertiesDto
    {
        [JsonPropertyName("propertiesType")]
        public string? Type { get; set; }

        [JsonPropertyName("ergonomics")]
        public double Ergonomics { get; set; }

        [JsonPropertyName("recoilVertical")]
        public double RecoilUp { get; set; }

        [JsonPropertyName("recoilHorizontal")]
        public double RecoilSideways { get; set; }

        [JsonPropertyName("capacity")]
        public int Capacity { get; set; }

        [JsonPropertyName("sightingRange")]
        public int SightRange { get; set; }

        [JsonPropertyName("increaseSize")]
        public PartGrowth? Growth { get; set; }

        [JsonPropertyName("increaseSizeForced")]
        public bool IsAlwaysBigger { get; set; }

        [JsonPropertyName("defaultPreset")]
        public string? DefaultPreset { get; set; }

        [JsonPropertyName("slots")]
        public List<JsonPartSlotDto>? Slots { get; set; }
    }

    private class JsonPartSlotDto
    {
        [JsonPropertyName("nameId")]
        public string? Name { get; set; }

        [JsonPropertyName("required")]
        public bool IsRequired { get; set; }

        [JsonPropertyName("filters")]
        public JsonPartFiltersDto? Filters { get; set; }
    }

    private class JsonPartFiltersDto
    {
        [JsonPropertyName("allowedItems")]
        public List<string>? Allowed { get; set; }
    }
}
