namespace TarkovHelper.Core;

// Pictures of items that came out after this version of the app, whose own
// set is only as new as the build. Without them a new item has no picture and
// the item key can't recognise it by sight.
public class ItemPictureRepository
{
    // Enough to be quick without hammering a volunteer-run server.
    private const int MaxParallel = 4;

    // A few items have no picture. An empty file stands for that, so they
    // aren't asked for every time.
    private static readonly TimeSpan TryMissingAgainAfter = TimeSpan.FromDays(7);

    private readonly HttpClient _http;
    private readonly string _shippedFolder;

    public ItemPictureRepository(string appDataFolder, string shippedFolder, HttpClient? httpClient = null)
    {
        Folder = Path.Combine(appDataFolder, "item-pictures");
        _shippedFolder = shippedFolder;
        _http = httpClient ?? new HttpClient();
    }

    public string Folder { get; }

    // Downloads what's missing. Returns every item whose picture is in Folder.
    public async Task<List<string>> DownloadMissingAsync(IEnumerable<string> itemIds, CancellationToken ct = default)
    {
        var missing = itemIds
            .Where(id => id.Length > 0 && id.All(char.IsAsciiLetterOrDigit)) // They end up in a file name.
            .Where(id => !File.Exists(Path.Combine(_shippedFolder, $"{id}.webp")))
            .ToList();
        if (missing.Count == 0)
        {
            return missing;
        }

        Directory.CreateDirectory(Folder);
        await Parallel.ForEachAsync(missing, new ParallelOptions { MaxDegreeOfParallelism = MaxParallel, CancellationToken = ct }, async (id, token) =>
        {
            var file = new FileInfo(PathOf(id));
            if (file.Exists && (file.Length > 0 || DateTime.UtcNow - file.LastWriteTimeUtc < TryMissingAgainAfter))
            {
                return;
            }

            try
            {
                using var response = await _http.GetAsync($"https://assets.tarkov.dev/{id}-grid-image.webp", token);
                if (response.IsSuccessStatusCode)
                {
                    await File.WriteAllBytesAsync(file.FullName, await response.Content.ReadAsByteArrayAsync(token), token);
                }
                else if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    await File.WriteAllBytesAsync(file.FullName, Array.Empty<byte>(), token);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException || (ex is OperationCanceledException && !token.IsCancellationRequested))
            {
                // Tried again the next time the app starts.
            }
        });

        return missing.Where(id => new FileInfo(PathOf(id)) is { Exists: true, Length: > 0 }).ToList();
    }

    public string PathOf(string itemId) => Path.Combine(Folder, $"{itemId}.webp");
}
