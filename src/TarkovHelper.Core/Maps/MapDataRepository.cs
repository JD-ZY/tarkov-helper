using System.Text.Json;
using System.Text.Json.Serialization;

namespace TarkovHelper.Core.Maps;

// Fetches and caches tarkov-dev's maps.json (the only source of map
// image/calibration data - the GraphQL API exposes none, see
// MapCalibration's remarks). Each top-level entry groups multiple
// "projection" variants per map; only the "interactive" one carries real
// transform/rotation data used for marker placement.
public class MapDataRepository
{
    private const string MapsJsonUrl = "https://raw.githubusercontent.com/the-hideout/tarkov-dev/main/src/data/maps.json";

    private readonly HttpClient _http;
    private readonly string _cacheFilePath;

    public MapDataRepository(HttpClient? httpClient, string appDataFolder)
    {
        _http = httpClient ?? new HttpClient();
        Directory.CreateDirectory(appDataFolder);
        _cacheFilePath = Path.Combine(appDataFolder, "maps-cache.json");
    }

    public Task<Dictionary<string, MapCalibration>> LoadCalibrationsAsync(
        bool forceRefresh = false, CancellationToken ct = default) =>
        JsonCache.LoadAsync(
            _cacheFilePath,
            forceRefresh,
            token => _http.GetStringAsync(MapsJsonUrl, token),
            rawJson => ParseInteractiveCalibrations(rawJson) is { Count: > 0 } calibrations ? calibrations : null,
            ct);

    // Internal (not private) so tests can feed raw JSON text directly.
    internal static Dictionary<string, MapCalibration> ParseInteractiveCalibrations(string rawJson)
    {
        var groups = JsonSerializer.Deserialize<List<MapGroupDto>>(rawJson) ?? new List<MapGroupDto>();
        var result = new Dictionary<string, MapCalibration>();

        foreach (var group in groups)
        {
            var interactive = group.Maps.FirstOrDefault(m => m.Projection == "interactive" && m.Transform is not null);
            if (interactive is null)
            {
                continue;
            }

            result[group.NormalizedName] = new MapCalibration
            {
                NormalizedName = group.NormalizedName,
                Key = interactive.Key ?? group.NormalizedName,
                Author = interactive.Author,
                SvgLayer = interactive.SvgLayer,
                Transform = interactive.Transform,
                CoordinateRotationDegrees = interactive.CoordinateRotation ?? 0f,
                SvgPath = interactive.SvgPath,
                TilePath = interactive.TilePath,
                TileSize = interactive.TileSize ?? 256,
                MinZoom = interactive.MinZoom ?? 0,
                MaxZoom = interactive.MaxZoom ?? 0,
                Bounds = interactive.Bounds,
                SvgBounds = interactive.SvgBounds,
                HeightRange = interactive.HeightRange is { Length: 2 }
                    ? new MapHeightExtent { MinHeight = interactive.HeightRange[0], MaxHeight = interactive.HeightRange[1] }
                    : null,
                Layers = (interactive.Layers ?? new List<MapLayerDto>()).Select(l => new MapLayer
                {
                    Name = l.Name ?? string.Empty,
                    SvgLayer = l.SvgLayer,
                    TilePath = l.TilePath,
                    Extents = (l.Extents ?? new List<MapExtentDto>())
                        .Where(e => e.Height is { Length: 2 })
                        .Select(e => new MapHeightExtent
                        {
                            MinHeight = e.Height![0],
                            MaxHeight = e.Height[1],
                            Areas = ParseAreas(e.Bounds),
                        })
                        .ToList(),
                }).ToList(),
                // label.position is [x, z] (verified against real Customs/
                // Woods label data), unlike the top-level bounds array
                // which is [lng,lat] i.e. effectively [x,z] too but built
                // via a different, swapped code path in tarkov-dev's own
                // source - these two are coincidentally the same order,
                // not a shared convention to assume elsewhere.
                Pois = (interactive.Labels ?? new List<MapLabelDto>())
                    .Where(l => l.Position is { Length: >= 2 } && l.Text is not null)
                    .Select(l => new MapPoi
                    {
                        Text = l.Text!,
                        X = l.Position![0],
                        Z = l.Position[1],
                        RotationDegrees = ParseNumber(l.Rotation) ?? 0,
                        Size = ParseNumber(l.Size) ?? 100,
                    })
                    .ToList(),
            };
        }

        return result;
    }

    // Each area is [[x, z], [x, z], "a name for people reading the file"].
    private static List<MapArea> ParseAreas(JsonElement bounds)
    {
        var areas = new List<MapArea>();
        if (bounds.ValueKind != JsonValueKind.Array)
        {
            return areas;
        }

        foreach (var area in bounds.EnumerateArray().Where(a => a.ValueKind == JsonValueKind.Array && a.GetArrayLength() >= 2))
        {
            var corners = area.EnumerateArray().Take(2)
                .Where(c => c.ValueKind == JsonValueKind.Array && c.GetArrayLength() >= 2)
                .Select(c => (X: c[0].GetSingle(), Z: c[1].GetSingle()))
                .ToList();
            if (corners.Count == 2)
            {
                areas.Add(new MapArea
                {
                    MinX = Math.Min(corners[0].X, corners[1].X),
                    MaxX = Math.Max(corners[0].X, corners[1].X),
                    MinZ = Math.Min(corners[0].Z, corners[1].Z),
                    MaxZ = Math.Max(corners[0].Z, corners[1].Z),
                });
            }
        }

        return areas;
    }

    // Mostly numbers, but the file is written by hand and has a few strings.
    private static float? ParseNumber(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number ? value.GetSingle()
            : value.ValueKind == JsonValueKind.String && float.TryParse(
                value.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number)
                ? number
                : null;

    private class MapGroupDto
    {
        [JsonPropertyName("normalizedName")]
        public string NormalizedName { get; set; } = string.Empty;

        [JsonPropertyName("maps")]
        public List<MapVariantDto> Maps { get; set; } = new();
    }

    private class MapVariantDto
    {
        [JsonPropertyName("key")]
        public string? Key { get; set; }

        [JsonPropertyName("projection")]
        public string? Projection { get; set; }

        [JsonPropertyName("transform")]
        public float[]? Transform { get; set; }

        [JsonPropertyName("coordinateRotation")]
        public float? CoordinateRotation { get; set; }

        [JsonPropertyName("svgPath")]
        public string? SvgPath { get; set; }

        [JsonPropertyName("svgLayer")]
        public string? SvgLayer { get; set; }

        [JsonPropertyName("author")]
        public string? Author { get; set; }

        [JsonPropertyName("tilePath")]
        public string? TilePath { get; set; }

        [JsonPropertyName("tileSize")]
        public int? TileSize { get; set; }

        [JsonPropertyName("minZoom")]
        public int? MinZoom { get; set; }

        [JsonPropertyName("maxZoom")]
        public int? MaxZoom { get; set; }

        [JsonPropertyName("heightRange")]
        public float[]? HeightRange { get; set; }

        [JsonPropertyName("bounds")]
        public float[][]? Bounds { get; set; }

        [JsonPropertyName("svgBounds")]
        public float[][]? SvgBounds { get; set; }

        [JsonPropertyName("layers")]
        public List<MapLayerDto>? Layers { get; set; }

        [JsonPropertyName("labels")]
        public List<MapLabelDto>? Labels { get; set; }
    }

    private class MapLabelDto
    {
        [JsonPropertyName("position")]
        public float[]? Position { get; set; }

        [JsonPropertyName("text")]
        public string? Text { get; set; }

        [JsonPropertyName("rotation")]
        public JsonElement Rotation { get; set; }

        [JsonPropertyName("size")]
        public JsonElement Size { get; set; }
    }

    private class MapLayerDto
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("svgLayer")]
        public string? SvgLayer { get; set; }

        [JsonPropertyName("tilePath")]
        public string? TilePath { get; set; }

        [JsonPropertyName("extents")]
        public List<MapExtentDto>? Extents { get; set; }
    }

    private class MapExtentDto
    {
        [JsonPropertyName("height")]
        public float[]? Height { get; set; }

        [JsonPropertyName("bounds")]
        public JsonElement Bounds { get; set; }
    }
}
