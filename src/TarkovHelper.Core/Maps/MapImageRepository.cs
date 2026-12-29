namespace TarkovHelper.Core.Maps;

// Downloads map images and keeps them on disk, so a map opens at once and
// works offline.
public class MapImageRepository
{
    // They're redrawn now and then when the game's maps change.
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);

    // Enough to be quick without hammering a volunteer-run server.
    private const int MaxParallelTiles = 6;

    private readonly HttpClient _http;
    private readonly string _appDataFolder;

    public MapImageRepository(string appDataFolder, HttpClient? httpClient = null)
    {
        _appDataFolder = appDataFolder;
        _http = httpClient ?? new HttpClient(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All });
    }

    public async Task<string> LoadSvgAsync(MapCalibration calibration, CancellationToken ct = default)
    {
        var path = Path.Combine(_appDataFolder, "map-images", $"{calibration.NormalizedName}.svg");
        return await JsonCache.LoadAsync(
            path,
            forceRefresh: false,
            token => _http.GetStringAsync(calibration.SvgPath!, token),
            text => text.Contains("<svg", StringComparison.Ordinal) ? text : null,
            ct,
            MaxAge);
    }

    // Every tile of one floor, by its position in the grid. Tiles that don't
    // exist are left out: a map's rectangle often reaches past its image.
    public async Task<Dictionary<(int X, int Y), byte[]>> LoadTilesAsync(
        string mapName, string tilePath, string? floor, int zoom, TileGrid grid, CancellationToken ct = default)
    {
        // The ground floor's folder has no name of its own because that's
        // where every tile used to go.
        var folder = Path.Combine(_appDataFolder, "map-tiles", mapName, floor is null ? $"{zoom}" : $"{SafeName(floor)}-{zoom}");
        var wanted = Enumerable.Range(grid.MinTileY, grid.TileCountY)
            .SelectMany(y => Enumerable.Range(grid.MinTileX, grid.TileCountX).Select(x => (X: x, Y: y)));

        var tiles = new Dictionary<(int, int), byte[]>();
        await Parallel.ForEachAsync(wanted, new ParallelOptions { MaxDegreeOfParallelism = MaxParallelTiles, CancellationToken = ct }, async (tile, token) =>
        {
            var url = tilePath.Replace("{z}", $"{zoom}").Replace("{x}", $"{tile.X}").Replace("{y}", $"{tile.Y}");
            if (await LoadTileAsync(url, Path.Combine(folder, $"{tile.X}_{tile.Y}.png"), token) is { } bytes)
            {
                lock (tiles)
                {
                    tiles[tile] = bytes;
                }
            }
        });

        return tiles;
    }

    private async Task<byte[]?> LoadTileAsync(string url, string path, CancellationToken ct)
    {
        if (File.Exists(path))
        {
            return await File.ReadAllBytesAsync(path, ct);
        }

        try
        {
            using var response = await _http.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(ct);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, bytes, ct);
            return bytes;
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    private static string SafeName(string name) => string.Concat(name.Where(c => char.IsLetterOrDigit(c) || c == '-'));
}
