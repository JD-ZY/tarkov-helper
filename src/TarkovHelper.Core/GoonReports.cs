using System.Text.Json;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

public class GoonReport
{
    public string Map { get; set; } = string.Empty;
    public DateTime SeenAt { get; set; } // UTC
}

// Where players last reported Knight, Big Pipe and Birdeye, who move between
// maps. One set per mode.
public class GoonReportRepository
{
    // Older ones say nothing about where they are now.
    private static readonly TimeSpan WorthShowingFor = TimeSpan.FromHours(24);

    private static readonly TimeSpan RefreshAfter = TimeSpan.FromHours(1);

    private readonly JsonTarkovDevClient _client;
    private readonly string _appDataFolder;

    public GoonReportRepository(JsonTarkovDevClient client, string appDataFolder)
    {
        _client = client;
        _appDataFolder = appDataFolder;
    }

    public Task<List<GoonReport>> LoadAsync(GameMode mode, bool forceRefresh = false, CancellationToken ct = default) =>
        JsonCache.LoadAsync(
            Path.Combine(_appDataFolder, $"goon-reports{ModeFiles.Suffix(mode)}.json"),
            forceRefresh,
            async token => JsonSerializer.Serialize(await _client.GetGoonReportsAsync(mode, token)),
            text => JsonSerializer.Deserialize<List<GoonReport>>(text),
            ct,
            RefreshAfter);

    // The latest one, or null if there's none recent enough.
    public static GoonReport? Latest(IEnumerable<GoonReport> reports, DateTime nowUtc) =>
        reports.Where(r => nowUtc - r.SeenAt < WorthShowingFor).MaxBy(r => r.SeenAt);

    public static string Describe(GoonReport report, DateTime nowUtc) =>
        $"The Goons were last reported on {Maps.MapNames.Display(report.Map)}, {Ago(report, nowUtc)}";

    public static string Ago(GoonReport report, DateTime nowUtc)
    {
        var age = nowUtc - report.SeenAt;
        return age.TotalMinutes < 60 ? $"{Math.Max(1, (int)age.TotalMinutes)} min ago"
            : (int)age.TotalHours == 1 ? "an hour ago"
            : $"{(int)age.TotalHours} hours ago";
    }
}
