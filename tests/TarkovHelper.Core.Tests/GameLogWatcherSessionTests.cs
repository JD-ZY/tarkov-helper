using TarkovHelper.Core.Logs;

namespace TarkovHelper.Core.Tests;

// Covers following EFT from one log folder to the next. EFT creates a new
// folder on every launch, and the watcher used to pick one at startup and
// never look again - so opening this app before EFT meant no tracking at all.
public class GameLogWatcherSessionTests : IDisposable
{
    private readonly string _logsRoot =
        Path.Combine(Path.GetTempPath(), "TarkovHelperSessionTests_" + Guid.NewGuid());

    private readonly GameLogWatcher _watcher = new();
    private readonly List<string> _taskIds = new();
    private readonly List<string?> _maps = new();

    public GameLogWatcherSessionTests()
    {
        Directory.CreateDirectory(_logsRoot);

        // Raised from the tailers' background threads.
        _watcher.TaskStatusChanged += (_, e) => { lock (_taskIds) { _taskIds.Add(e.TaskId); } };
        _watcher.MapLoaded += (_, e) => { lock (_maps) { _maps.Add(e.MapNameId); } };
    }

    public void Dispose()
    {
        _watcher.Dispose();
        Directory.Delete(_logsRoot, recursive: true);
    }

    private string CreateSession(string timestamp)
    {
        var folder = Path.Combine(_logsRoot, $"log_{timestamp}_1.4.0.0.49581");
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static void WriteApplicationLog(string folder, string map) =>
        File.WriteAllText(Path.Combine(folder, "application_000.log"),
            "2026-12-28 15:00:00.000 +00:00|Info|application|TRACE-NetworkGameCreate profileStatus: " +
            $"'Location: {map}, RaidMode: Online, shortId: ABC123'\n");

    private static void WriteNotificationsLog(string folder, string taskId) =>
        File.WriteAllText(Path.Combine(folder, "push-notifications_000.log"),
            "2026-12-28 15:00:00.000 +00:00|Info|push-notifications|Got notification | ChatMessageReceived\n" +
            "{\n  \"message\": {\n    \"type\": 10,\n    \"templateId\": \"" + taskId + " 0\"\n  }\n}\n");

    private static async Task<bool> EventuallyContains<T>(List<T> items, T expected)
    {
        for (var i = 0; i < 100; i++)
        {
            lock (items)
            {
                if (items.Contains(expected))
                {
                    return true;
                }
            }

            await Task.Delay(50);
        }

        return false;
    }

    [Fact]
    public async Task EftLaunchedAfterStart_SwitchesToTheNewSession()
    {
        WriteApplicationLog(CreateSession("2026.12.27_10-00-00"), "bigmap");
        Assert.True(_watcher.Start(_logsRoot));
        Assert.True(await EventuallyContains(_maps, "bigmap"));

        var newSession = CreateSession("2026.12.28_14-55-08");
        WriteApplicationLog(newSession, "Woods");
        WriteNotificationsLog(newSession, "new-task");
        _watcher.CheckForNewSession();

        Assert.True(await EventuallyContains(_maps, "Woods"));
        Assert.True(await EventuallyContains(_taskIds, "new-task"));
    }

    [Fact]
    public async Task NoSessionsAtStart_AttachesOnceOneAppears()
    {
        Assert.False(_watcher.Start(_logsRoot));

        WriteApplicationLog(CreateSession("2026.12.28_14-55-08"), "Woods");
        _watcher.CheckForNewSession();

        Assert.True(await EventuallyContains(_maps, "Woods"));
    }

    [Fact]
    public async Task LogFilesCreatedAfterTheirFolder_AreStillPickedUp()
    {
        var session = CreateSession("2026.12.28_14-55-08");
        Assert.False(_watcher.Start(_logsRoot));

        WriteApplicationLog(session, "Woods");
        _watcher.CheckForNewSession();
        Assert.True(await EventuallyContains(_maps, "Woods"));

        WriteNotificationsLog(session, "late-task");
        _watcher.CheckForNewSession();
        Assert.True(await EventuallyContains(_taskIds, "late-task"));
    }

    // Replaying the same session twice would, for example, reopen quests the
    // player has since finished.
    [Fact]
    public async Task UnchangedOrOlderSession_IsNotReadAgain()
    {
        var older = CreateSession("2026.12.27_10-00-00");
        WriteApplicationLog(older, "bigmap");
        WriteNotificationsLog(older, "old-task");
        var current = CreateSession("2026.12.28_14-55-08");
        WriteApplicationLog(current, "Woods");

        _watcher.Start(_logsRoot);
        Assert.True(await EventuallyContains(_maps, "Woods"));
        _watcher.CheckForNewSession();

        // As if the player had cleared out their latest logs.
        // Retried because the tailer may briefly have the file open.
        for (var attempt = 0; Directory.Exists(current); attempt++)
        {
            try
            {
                Directory.Delete(current, recursive: true);
            }
            catch (IOException) when (attempt < 20)
            {
                await Task.Delay(50);
            }
        }

        _watcher.CheckForNewSession();
        await Task.Delay(300);

        Assert.Equal(new[] { "Woods" }, _maps);
        Assert.Empty(_taskIds);
    }
}
