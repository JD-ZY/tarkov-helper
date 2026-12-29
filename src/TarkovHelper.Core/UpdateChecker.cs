using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace TarkovHelper.Core;

// Sha256 is null for a release from before GitHub listed checksums.
public record UpdateInfo(Version Version, string ZipDownloadUrl, string ReleaseUrl, string? Sha256 = null, string Notes = "");

// Checks GitHub Releases for a newer build than the one currently running.
// Uses the unauthenticated REST API (60 req/hour per IP is more than enough
// for a once-per-launch check) - the repo is public, so no token is needed.
public class UpdateChecker
{
    private readonly HttpClient _http;
    private readonly string _owner;
    private readonly string _repo;

    public UpdateChecker(string owner, string repo, HttpClient? httpClient = null)
    {
        _owner = owner;
        _repo = repo;
        _http = httpClient ?? new HttpClient();

        // GitHub's REST API rejects requests with no User-Agent header.
        if (_http.DefaultRequestHeaders.UserAgent.Count == 0)
        {
            _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("TarkovHelper", "1.0"));
        }
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
    }

    // Returns null if already up to date, no releases exist yet, or the
    // check fails for any reason (network down, rate-limited, etc.) - an
    // update check must never block or crash normal app startup.
    public async Task<UpdateInfo?> CheckForUpdateAsync(Version currentVersion, CancellationToken ct = default)
    {
        try
        {
            var url = $"https://api.github.com/repos/{_owner}/{_repo}/releases/latest";
            using var response = await _http.GetAsync(url, ct);

            // A repo with no releases yet returns 404 - not an error, just
            // "nothing to update to".
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var root = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);

            if (!root.TryGetProperty("tag_name", out var tagElement) || tagElement.GetString() is not string tagName)
            {
                return null;
            }

            // Release tags are "vX.Y.Z" (see RELEASING.md) - strip the "v"
            // so System.Version can parse it directly.
            var versionText = tagName.StartsWith('v') ? tagName[1..] : tagName;
            if (!Version.TryParse(versionText, out var latestVersion) || latestVersion <= currentVersion)
            {
                return null;
            }

            if (!root.TryGetProperty("assets", out var assetsElement) || assetsElement.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            // The release's zip asset is expected to be named
            // "TarkovHelper.zip" (see RELEASING.md) - skip auto-generated
            // "Source code" archives GitHub attaches to every release.
            string? zipUrl = null;
            string? sha256 = null;
            foreach (var asset in assetsElement.EnumerateArray())
            {
                if (asset.TryGetProperty("name", out var nameEl) &&
                    string.Equals(nameEl.GetString(), "TarkovHelper.zip", StringComparison.OrdinalIgnoreCase) &&
                    asset.TryGetProperty("browser_download_url", out var urlEl))
                {
                    zipUrl = urlEl.GetString();
                    sha256 = asset.TryGetProperty("digest", out var digest) && digest.ValueKind == JsonValueKind.String &&
                        digest.GetString()!.StartsWith("sha256:", StringComparison.Ordinal)
                            ? digest.GetString()!["sha256:".Length..]
                            : null;
                    break;
                }
            }

            if (zipUrl is null)
            {
                return null;
            }

            var releaseUrl = root.TryGetProperty("html_url", out var htmlUrlEl) ? htmlUrlEl.GetString() ?? url : url;

            var notes = root.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.String ? body.GetString()! : string.Empty;

            return new UpdateInfo(latestVersion, zipUrl, releaseUrl, sha256, notes);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            return null;
        }
    }

    // progress goes from 0 to 1. Throws if what arrives isn't what the
    // release says it should be, so a broken download is never installed.
    public async Task<string> DownloadUpdateZipAsync(
        UpdateInfo update, string destinationPath, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(update.ZipDownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        var totalBytes = response.Content.Headers.ContentLength ?? 0;

        await using (var httpStream = await response.Content.ReadAsStreamAsync(ct))
        await using (var fileStream = File.Create(destinationPath))
        {
            var buffer = new byte[81920];
            long received = 0;
            int read;
            while ((read = await httpStream.ReadAsync(buffer, ct)) > 0)
            {
                await fileStream.WriteAsync(buffer.AsMemory(0, read), ct);
                received += read;
                if (totalBytes > 0)
                {
                    progress?.Report((double)received / totalBytes);
                }
            }
        }

        if (update.Sha256 is { } expected)
        {
            await using var downloaded = File.OpenRead(destinationPath);
            var actual = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(downloaded, ct));
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            {
                downloaded.Close();
                File.Delete(destinationPath);
                throw new InvalidDataException("The download was damaged. Try again later.");
            }
        }

        return destinationPath;
    }
}
