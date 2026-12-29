namespace TarkovHelper.Core;

// Shared disk-cache policy for everything fetched from tarkov.dev (quests,
// hideout, ammo, map calibration): use the cached copy while it's recent,
// refetch once it's older than MaxAge, and fall back to the old copy if that
// refetch fails so the app still works offline.
//
// Real bug this exists to fix: caches used to be kept forever unless the
// player clicked Refresh (or, for map calibration, deleted the file by hand),
// so installs kept showing quests from several game patches ago.
internal static class JsonCache
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);

    // Upper bound on an automatic refetch when there's an old copy to show
    // instead - without it, a hanging connection would hold up startup for
    // HttpClient's full 100 second default.
    private static readonly TimeSpan BackgroundRefreshTimeout = TimeSpan.FromSeconds(30);

    // fetch returns the exact text to store on disk; parse turns that text
    // (cached or fresh) into the result, returning null if it's not usable -
    // e.g. an old schema version, or a response with no entries in it, which
    // must never replace a good cache.
    //
    // A forced refresh reports failure to the caller rather than quietly
    // returning old data, since the player explicitly asked for new data.
    public static async Task<T> LoadAsync<T>(
        string cacheFilePath,
        bool forceRefresh,
        Func<CancellationToken, Task<string>> fetch,
        Func<string, T?> parse,
        CancellationToken ct,
        TimeSpan? maxAge = null) where T : class
    {
        var cached = forceRefresh ? null : await ReadCachedAsync(cacheFilePath, parse, ct);
        if (cached is not null && DateTime.UtcNow - File.GetLastWriteTimeUtc(cacheFilePath) < (maxAge ?? MaxAge))
        {
            return cached;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (cached is not null)
        {
            timeout.CancelAfter(BackgroundRefreshTimeout);
        }

        try
        {
            var text = await fetch(timeout.Token);
            var fresh = parse(text) ?? throw new InvalidOperationException("tarkov.dev returned no usable data.");
            await WriteAsync(cacheFilePath, text, ct);
            return fresh;
        }
        catch (Exception) when (cached is not null && !ct.IsCancellationRequested)
        {
            return cached;
        }
    }

    private static async Task<T?> ReadCachedAsync<T>(string path, Func<string, T?> parse, CancellationToken ct) where T : class
    {
        try
        {
            return File.Exists(path) ? parse(await File.ReadAllTextAsync(path, ct)) : null;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException)
        {
            return null;
        }
    }

    // Written to a temp file and moved into place so a crash mid-write can't
    // leave a truncated cache. Failing to save is not a reason to discard
    // data that was fetched successfully.
    private static async Task WriteAsync(string path, string text, CancellationToken ct)
    {
        var tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(tempPath, text, ct);
            File.Move(tempPath, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try
            {
                File.Delete(tempPath);
            }
            catch (Exception deleteEx) when (deleteEx is IOException or UnauthorizedAccessException)
            {
                // Best-effort cleanup only.
            }
        }
    }
}
