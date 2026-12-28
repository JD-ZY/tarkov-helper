using System.Text.Json;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Logs;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.Tests;

// The quest list must describe the character being played now. EFT keeps old
// logs, so without noticing wipes and new seasons the app replayed previous
// characters' quests into the current one on every launch.
public class NewCharacterTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "TarkovHelperCharacterTests_" + Guid.NewGuid());

    private string LogsRoot => Path.Combine(_root, "Logs");
    private string DataFolder => Path.Combine(_root, "Data");

    public NewCharacterTests()
    {
        Directory.CreateDirectory(LogsRoot);
        Directory.CreateDirectory(DataFolder);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static string Started(string time, string id) => QuestEvent(time, id, 10);
    private static string Finished(string time, string id) => QuestEvent(time, id, 12);

    private static string QuestEvent(string time, string id, int type) =>
        $"{time}.000|1.4.0.0.49581|Info|push-notifications|Got notification | ChatMessageReceived\n" +
        "{\n  \"message\": {\n    \"type\": " + type + ",\n    \"templateId\": \"" + id + " 0\"\n  }\n}\n";

    // Line format copied from a real backend_000.log.
    private static string Created(string time, string host) =>
        $"{time}.100|1.4.0.0.49581|Info|backend|---> Request HTTPS, id [42]: URL: https://{host}.escapefromtarkov.com/client/game/profile/create. \n" +
        $"{time}.362|1.4.0.0.49581|Info|backend|<--- Response HTTPS, id [42]: URL: https://{host}.escapefromtarkov.com/client/game/profile/create, DownloadSeconds: 2.253, responseText: \n";

    private void WriteSession(string folderTime, string mode, string notifications, string backend = "")
    {
        var folder = Path.Combine(LogsRoot, $"log_{folderTime}_1.4.0.0.49581");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "application_000.log"),
            $"2026-01-01 00:00:00.000|1.4.0.0.49581|Info|application|Session mode: {mode}\n");
        File.WriteAllText(Path.Combine(folder, "push-notifications_000.log"), notifications);
        File.WriteAllText(Path.Combine(folder, "backend_000.log"), backend);
        File.WriteAllText(Path.Combine(folder, "backend_queue_000.log"), string.Empty);
    }

    // What MainWindow does at startup.
    private QuestRepository Launch()
    {
        var quests = new List<TaskStatusChangedEventArgs>();
        var characters = new List<CharacterCreatedEventArgs>();
        using var watcher = new GameLogWatcher();
        watcher.TaskStatusChanged += (_, e) => quests.Add(e);
        watcher.CharacterCreated += (_, e) => characters.Add(e);
        watcher.ReplayHistory(LogsRoot);

        var repo = new QuestRepository(new JsonTarkovDevClient(), DataFolder);
        repo.SyncWithLogs(quests, characters);
        return repo;
    }

    private string[] Ids(string file)
    {
        var path = Path.Combine(DataFolder, file);
        return File.Exists(path) ? JsonSerializer.Deserialize<string[]>(File.ReadAllText(path))!.Order().ToArray() : [];
    }

    private void SaveIds(string file, params string[] ids) =>
        File.WriteAllText(Path.Combine(DataFolder, file), JsonSerializer.Serialize(ids));

    [Fact]
    public void NewSeason_DropsPreviousCharactersQuests_AndShowsReacceptedOnesAsActive()
    {
        WriteSession("2026.08.03_18-19-25", "PvpSeason",
            Started("2026-08-03 18:55:54", "first-in-line") + Finished("2026-08-03 21:50:35", "first-in-line") +
            Started("2026-08-05 10:00:00", "never-finished"),
            Created("2026-08-03 18:24:43", "gw-pvp-season"));
        WriteSession("2026.12.28_14-55-08", "PvpSeason",
            Started("2026-12-28 15:10:41", "first-in-line"),
            Created("2026-12-28 15:05:26", "gw-pvp-season"));

        Launch();

        Assert.Equal(["first-in-line"], Ids("active-quests-season.json"));
        Assert.Empty(Ids("quest-progress-season.json"));
    }

    // A quest finished earlier in the same session as the reset must go too.
    [Fact]
    public void QuestsFromBeforeTheResetInTheSameSession_AreIgnored()
    {
        WriteSession("2026.12.28_14-55-08", "PvpSeason",
            Started("2026-12-28 14:58:00", "old") + Started("2026-12-28 15:10:41", "new"),
            Created("2026-12-28 15:05:26", "gw-pvp-season"));

        Launch();

        Assert.Equal(["new"], Ids("active-quests-season.json"));
    }

    [Fact]
    public void NewCharacterInOneMode_LeavesOtherModesAlone()
    {
        WriteSession("2026.08.01_10-00-00", "Regular", Finished("2026-08-01 10:10:00", "pvp-quest"));
        WriteSession("2026.08.02_10-00-00", "Pve", Finished("2026-08-02 10:10:00", "pve-quest"));
        WriteSession("2026.12.28_14-55-08", "PvpSeason",
            Started("2026-12-28 15:10:41", "season-quest"), Created("2026-12-28 15:05:26", "gw-pvp-season"));

        Launch();

        Assert.Equal(["pvp-quest"], Ids("quest-progress.json"));
        Assert.Equal(["pve-quest"], Ids("quest-progress-pve.json"));
        Assert.Equal(["season-quest"], Ids("active-quests-season.json"));
        Assert.Empty(Ids("active-quests.json"));
    }

    [Fact]
    public void RelaunchingAfterAReset_KeepsQuestsTickedOffByHandSince()
    {
        WriteSession("2026.12.28_14-55-08", "PvpSeason",
            Started("2026-12-28 15:10:41", "quest"), Created("2026-12-28 15:05:26", "gw-pvp-season"));

        Launch().SetTaskComplete("quest", true, GameMode.PvpSeason);
        Launch();

        Assert.Equal(["quest"], Ids("quest-progress-season.json"));
    }

    [Fact]
    public void ResetProgress_IsBackedUp()
    {
        SaveIds("quest-progress-season.json", "hand-ticked");
        WriteSession("2026.12.28_14-55-08", "PvpSeason", "", Created("2026-12-28 15:05:26", "gw-pvp-season"));

        Launch();

        Assert.Empty(Ids("quest-progress-season.json"));
        Assert.Equal(["hand-ticked"], Ids("quest-progress-season.before-20261228-150526.json"));
    }

    // Installs from before permanent and seasonal PvP were told apart.
    [Fact]
    public void UpgradingSharedPvpProgress_GivesEachCharacterItsOwn()
    {
        SaveIds("quest-progress.json", "season-only", "pvp-only", "hand-ticked");
        WriteSession("2025.11.18_14-18-32", "Regular", Finished("2025-11-18 15:00:00", "pvp-only"));
        WriteSession("2026.08.05_10-00-00", "PvpSeason", Finished("2026-08-05 11:00:00", "season-only"));

        Launch();

        Assert.Equal(["hand-ticked", "pvp-only"], Ids("quest-progress.json"));
        Assert.Contains("season-only", Ids("quest-progress-season.json"));
        Assert.Contains("hand-ticked", Ids("quest-progress-season.json"));
    }

    [Theory]
    [InlineData("gw-pve", GameMode.Pve)]
    [InlineData("gw-pvp", GameMode.Regular)]
    [InlineData("gw-pvp-season", GameMode.PvpSeason)]
    public void CreationRequest_IsReportedOnceForTheRightMode(string host, GameMode expected)
    {
        var watcher = new GameLogWatcher();
        var created = new List<CharacterCreatedEventArgs>();
        watcher.CharacterCreated += (_, e) => created.Add(e);

        watcher.ProcessBackendChunk(
            Created("2026-12-28 15:05:26", host) +
            $"2026-12-28 15:06:00.000|1.4.0.0.49581|Info|backend|<--- Response HTTPS, id [43]: URL: https://{host}.escapefromtarkov.com/client/game/profile/list, DownloadSeconds: 1\n");

        var single = Assert.Single(created);
        Assert.Equal(expected, single.Mode);
        Assert.Equal(new DateTime(2026, 12, 28, 15, 5, 26, 362), single.Time);
    }

    [Fact]
    public void QuestAcceptedAgainWhileRunning_IsNoLongerComplete()
    {
        var repo = new QuestRepository(new JsonTarkovDevClient(), DataFolder);
        repo.SetTaskComplete("repeatable", true, GameMode.PvpSeason);

        repo.SetTaskActive("repeatable", true, GameMode.PvpSeason);

        Assert.Empty(Ids("quest-progress-season.json"));
        Assert.Equal(["repeatable"], Ids("active-quests-season.json"));
    }
}
