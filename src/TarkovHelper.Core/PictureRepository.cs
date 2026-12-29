using System.Collections.Concurrent;

namespace TarkovHelper.Core;

// Pictures of bosses and quests, downloaded the first time they're shown.
public class PictureRepository
{
    private const string Source = "https://assets.tarkov.dev/";

    private readonly HttpClient _http;
    private readonly string _folder;

    // Several rows can want the same picture at once.
    private readonly ConcurrentDictionary<string, Task<string?>> _loading = new();

    public PictureRepository(string appDataFolder, HttpClient? httpClient = null)
    {
        _folder = Path.Combine(appDataFolder, "pictures");
        _http = httpClient ?? new HttpClient();
    }

    // Path of the picture's file, or null if there isn't one to be had.
    public Task<string?> LoadAsync(string? url)
    {
        // The address comes from downloaded data and ends up in a file name.
        var name = url is not null && url.StartsWith(Source, StringComparison.Ordinal) ? url[Source.Length..] : string.Empty;
        return name.Length > 0 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')
            ? _loading.GetOrAdd(name, DownloadAsync)
            : Task.FromResult<string?>(null);
    }

    private async Task<string?> DownloadAsync(string name)
    {
        var path = Path.Combine(_folder, name);
        if (File.Exists(path))
        {
            return path;
        }

        try
        {
            var bytes = await _http.GetByteArrayAsync(Source + name);
            Directory.CreateDirectory(_folder);
            await File.WriteAllBytesAsync(path, bytes);
            return path;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            // Try again the next time it's shown.
            _loading.TryRemove(name, out _);
            return null;
        }
    }
}
