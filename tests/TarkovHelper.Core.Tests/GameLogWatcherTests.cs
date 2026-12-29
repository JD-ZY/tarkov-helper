using TarkovHelper.Core.Logs;

namespace TarkovHelper.Core.Tests;

public class GameLogWatcherTests
{
    private const string TimestampPrefix = "2026-08-08 14:30:05.123 +00:00|";

    [Fact]
    public void SessionModePve_FiresGameModeChangedAndUpdatesCurrentGameMode()
    {
        var watcher = new GameLogWatcher();
        GameModeChangedEventArgs? received = null;
        watcher.GameModeChanged += (_, e) => received = e;

        var line = TimestampPrefix + "application|Session mode: Pve\n";
        watcher.ProcessChunk(line, isApplicationLog: true);

        Assert.NotNull(received);
        Assert.Equal(Models.GameMode.Pve, received!.Mode);
        Assert.Equal(Models.GameMode.Pve, watcher.CurrentGameMode);
    }

    [Fact]
    public void SessionModePvpSeason_IsItsOwnGameMode()
    {
        var watcher = new GameLogWatcher();
        GameModeChangedEventArgs? received = null;
        watcher.GameModeChanged += (_, e) => received = e;

        var line = TimestampPrefix + "application|Session mode: PvpSeason\n";
        watcher.ProcessChunk(line, isApplicationLog: true);

        Assert.NotNull(received);
        Assert.Equal(Models.GameMode.PvpSeason, received!.Mode);
    }

    [Fact]
    public void SessionModeUnchanged_DoesNotRefireGameModeChanged()
    {
        var watcher = new GameLogWatcher();
        var fireCount = 0;
        watcher.GameModeChanged += (_, _) => fireCount++;

        var lines = TimestampPrefix + "application|Session mode: Pve\n" +
                    TimestampPrefix + "application|Session mode: Pve\n";
        watcher.ProcessChunk(lines, isApplicationLog: true);

        Assert.Equal(1, fireCount);
    }

    [Fact]
    public void SceneLoadingLine_FiresMapLoadingEvent()
    {
        var watcher = new GameLogWatcher();
        MapLoadingEventArgs? received = null;
        watcher.MapLoading += (_, e) => received = e;

        var line = TimestampPrefix + "application|scene preset path:maps/factory_day.bundle rcid:factory4_day.scenespreset.asset\n";
        watcher.ProcessChunk(line, isApplicationLog: true);

        Assert.NotNull(received);
        Assert.Equal("maps/factory_day.bundle", received!.ScenePath);
    }

    // Written the way the game does, over several lines. The app may read the
    // file at any point in between.
    [Fact]
    public void Notification_ReadWhileStillBeingWritten_IsNotLost()
    {
        const string notification =
            "2026-12-28 15:56:13.120|1.4.0.0.49581|Info|push-notifications|Got notification | ChatMessageReceived\n" +
            "{\n  \"type\": \"new_message\",\n  \"message\": {\n    \"type\": 10,\n    \"templateId\": \"quest1 description\"\n  }\n}\n";
        const string next = "2026-12-28 15:56:13.121|1.4.0.0.49581|Info|push-notifications|NotificationMessageProcessor.ProcessMessage\n";

        for (var i = 1; i < notification.Length; i++)
        {
            var watcher = new GameLogWatcher();
            var accepted = new List<string>();
            watcher.TaskStatusChanged += (_, e) => accepted.Add(e.TaskId);

            // Only whole lines get here.
            var split = notification.LastIndexOf('\n', i - 1) + 1;
            watcher.ProcessChunk(notification[..split], isApplicationLog: false);
            watcher.ProcessChunk(notification[split..] + next, isApplicationLog: false);
            watcher.ProcessChunk(notification.Replace("quest1", "quest2"), isApplicationLog: false);

            Assert.Equal(new[] { "quest1", "quest2" }, accepted);
        }
    }

    [Fact]
    public async Task Tailer_OnlyPassesOnWholeLines()
    {
        var path = Path.Combine(Path.GetTempPath(), $"TarkovHelperTests_{Guid.NewGuid()}.log");
        var received = new System.Collections.Concurrent.ConcurrentQueue<string>();
        try
        {
            File.WriteAllText(path, "one\ntwo is not fin");
            using var tailer = new LogFileTailer(path, TimeSpan.FromMilliseconds(20), skipExistingContent: false);
            tailer.NewLogData += (_, text) => received.Enqueue(text);
            tailer.Start();
            await Task.Delay(300);
            Assert.Equal(new[] { "one\n" }, received);

            File.AppendAllText(path, "ished\n");
            for (var i = 0; i < 100 && received.Count < 2; i++)
            {
                await Task.Delay(20);
            }
            Assert.Equal(new[] { "one\n", "two is not finished\n" }, received);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // Lines as the game writes them. Interchange's is capitalised unlike the
    // others, so it used to be missed, and night Factory's name wasn't known.
    [Theory]
    [InlineData("maps/shopping_mall.bundle rcid:Shopping_Mall.ScenesPreset.asset", "Interchange")]
    [InlineData("maps/city_preset.bundle rcid:city.scenespreset.asset", "TarkovStreets")]
    [InlineData("maps/factory_night_preset.bundle rcid:factory_night.scenespreset.asset", "factory4_night")]
    [InlineData("maps/new_preset.bundle rcid:new_map.scenespreset.asset", "new_map")]
    public void SceneLoadingLine_NamesTheMapWithoutANetworkLine(string scene, string expected)
    {
        var watcher = new GameLogWatcher();
        MapLoadingEventArgs? loading = null;
        MapLoadedEventArgs? loaded = null;
        watcher.MapLoading += (_, e) => loading = e;
        watcher.MapLoaded += (_, e) => loaded = e;

        watcher.ProcessChunk($"2026-12-28 22:00:57.004|1.4.0.0.49581|Info|application|scene preset path:{scene}\n", isApplicationLog: true);
        watcher.ProcessChunk(TimestampPrefix + "application|GameStarted:1(1) real:1(1) diff:1\n", isApplicationLog: true);

        Assert.Equal(expected, loading!.MapNameId);
        Assert.Equal(new DateTime(2026, 12, 28, 22, 0, 57, 4), loading.Time);
        Assert.Equal(expected, loaded!.MapNameId);
    }

    [Theory]
    [InlineData("0123456789abcdef01234567", false)]
    [InlineData("0123456789abcdef01234568", true)]
    public void MatchFoundLine_KnowsAScavByItsProfile(string raidProfile, bool isScav)
    {
        var watcher = new GameLogWatcher();
        MapLoadedEventArgs? received = null;
        watcher.MapLoaded += (_, e) => received = e;

        watcher.ProcessChunk(
            TimestampPrefix + "application|PrepareSelectedProfileLocally ProfileId:0123456789abcdef01234567 AccountId:1\n" +
            TimestampPrefix + $"application|TRACE-NetworkGameCreate profileStatus: 'Profileid: {raidProfile}, Status: Busy, RaidMode: Online, Location: bigmap, shortId: A1B2C3'\n",
            isApplicationLog: true);

        Assert.Equal(isScav, received!.IsKnownScav);
    }

    // Verified against a real live PvE application.log: PvE (and, by the
    // same code path, Practice) raids never emit the "TRACE-NetworkGameCreate
    // profileStatus, Location: ..., RaidMode: ..., shortId: ..." line at
    // all - they log "TRACE-NetworkGameMatching" instead. Without this
    // fallback, MapLoaded (and therefore the whole map window) never
    // updates for PvE/Practice raids. GameStarted does still fire in that
    // real log, so it's used as the trigger, with rcid (captured off the
    // earlier scene-preset line) supplying the map id TRACE-NetworkGameCreate
    // would otherwise have provided.
    [Fact]
    public void SceneLoadingThenGameStarted_WithoutNetworkGameCreate_FiresMapLoadedFromRcid()
    {
        var watcher = new GameLogWatcher();
        MapLoadedEventArgs? received = null;
        watcher.MapLoaded += (_, e) => received = e;

        var lines = TimestampPrefix + "application|scene preset path:maps/customs_preset.bundle rcid:bigmap.scenespreset.asset\n" +
                    TimestampPrefix + "application|GameStarted\n";
        watcher.ProcessChunk(lines, isApplicationLog: true);

        Assert.NotNull(received);
        Assert.Equal("bigmap", received!.MapNameId);
    }

    [Fact]
    public void SceneLoadingThenNetworkGameCreateThenGameStarted_DoesNotFireMapLoadedTwice()
    {
        var watcher = new GameLogWatcher();
        var fireCount = 0;
        watcher.MapLoaded += (_, _) => fireCount++;

        var lines = TimestampPrefix + "application|scene preset path:maps/customs_preset.bundle rcid:bigmap.scenespreset.asset\n" +
                    TimestampPrefix + "application|TRACE-NetworkGameCreate profileStatus, Location: bigmap, RaidMode: Online, shortId: A1B2C3\n" +
                    TimestampPrefix + "application|GameStarted\n";
        watcher.ProcessChunk(lines, isApplicationLog: true);

        Assert.Equal(1, fireCount);
    }

    [Fact]
    public void MatchFoundLine_FiresMapLoadedEventWithParsedFields()
    {
        var watcher = new GameLogWatcher();
        MapLoadedEventArgs? received = null;
        watcher.MapLoaded += (_, e) => received = e;

        var line = TimestampPrefix +
            "application|TRACE-NetworkGameCreate profileStatus, Location: bigmap, RaidMode: Online, shortId: A1B2C3\n";
        watcher.ProcessChunk(line, isApplicationLog: true);

        Assert.NotNull(received);
        Assert.Equal("bigmap", received!.MapNameId);
        Assert.True(received.IsOnline);
        Assert.Equal("A1B2C3", received.RaidId);
    }

    [Fact]
    public void OfflineRaid_IsOnlineIsFalse()
    {
        var watcher = new GameLogWatcher();
        MapLoadedEventArgs? received = null;
        watcher.MapLoaded += (_, e) => received = e;

        var line = TimestampPrefix +
            "application|TRACE-NetworkGameCreate profileStatus, Location: factory4_day, RaidMode: Offline, shortId: X9Y8Z7\n";
        watcher.ProcessChunk(line, isApplicationLog: true);

        Assert.NotNull(received);
        Assert.False(received!.IsOnline);
    }

    [Fact]
    public void GameStartingLine_FiresRaidStarting()
    {
        var watcher = new GameLogWatcher();
        var fired = false;
        watcher.RaidStarting += (_, _) => fired = true;

        watcher.ProcessChunk(TimestampPrefix + "application|GameStarting\n", isApplicationLog: true);

        Assert.True(fired);
    }

    [Fact]
    public void GameStartedLine_FiresRaidStarted()
    {
        var watcher = new GameLogWatcher();
        var fired = false;
        watcher.RaidStarted += (_, _) => fired = true;

        watcher.ProcessChunk(TimestampPrefix + "application|GameStarted\n", isApplicationLog: true);

        Assert.True(fired);
    }

    // How raids really end in the logs now. The anti-cheat also exits when
    // there was no raid.
    [Theory]
    [InlineData("BEClient exit successfully")]
    [InlineData("Session mode: PvpSeason")] // EFT closed mid-raid and started again
    public void RaidExited_FiresOncePerRaid(string endLine)
    {
        var watcher = new GameLogWatcher();
        var exits = 0;
        watcher.RaidExited += (_, _) => exits++;
        void Log(string message) => watcher.ProcessChunk(TimestampPrefix + "application|" + message + "\n", isApplicationLog: true);

        Log(endLine);
        Assert.Equal(0, exits);

        Log("GameStarted:87.4(11.34) real:105.65(12.01) diff:18.25");
        Assert.Equal(0, exits);
        Log(endLine);
        Log(endLine);
        Assert.Equal(1, exits);
    }

    [Fact]
    public void UserMatchOverNotification_FiresRaidExitedWithLocationAndRaidId()
    {
        var watcher = new GameLogWatcher();
        RaidExitedEventArgs? received = null;
        watcher.RaidExited += (_, e) => received = e;

        var line = TimestampPrefix + "Got notification | UserMatchOver\n" +
                   "{\n\"location\": \"bigmap\",\n\"shortId\": \"A1B2C3\"\n}\n";
        watcher.ProcessChunk(line, isApplicationLog: false);

        Assert.NotNull(received);
        Assert.Equal("bigmap", received!.Location);
        Assert.Equal("A1B2C3", received.RaidId);
    }

    [Theory]
    [InlineData(10, QuestTaskStatus.Started)]
    [InlineData(11, QuestTaskStatus.Failed)]
    [InlineData(12, QuestTaskStatus.Finished)]
    public void ChatMessageReceived_TaskStatusRange_FiresTaskStatusChanged(int typeCode, QuestTaskStatus expectedStatus)
    {
        var watcher = new GameLogWatcher();
        TaskStatusChangedEventArgs? received = null;
        watcher.TaskStatusChanged += (_, e) => received = e;

        // The json capture group is (?<json>^\{[\s\S]+?^\})? - both the '{'
        // and matching '}' must be alone at the start of a line, with no
        // OTHER line-start '}' occurring first. Single-line JSON never
        // matches (its '}' isn't at a line start) and JSON pretty-printed
        // with a nested object's '}' alone on its own line truncates early.
        // This is inherited as-is from TarkovMonitor's own logPattern, so it
        // only works when the outermost '}' is the first line-start '}' -
        // i.e. nested object closes share a line with something else, as
        // this fixture does.
        var line = TimestampPrefix + "Got notification | ChatMessageReceived\n" +
                   "{\n\"message\": {\"type\": " + typeCode + ", \"templateId\": \"5ac3b93586f77468d543d1a4 0\"}\n}\n";
        watcher.ProcessChunk(line, isApplicationLog: false);

        Assert.NotNull(received);
        Assert.Equal("5ac3b93586f77468d543d1a4", received!.TaskId);
        Assert.Equal(expectedStatus, received.Status);
    }

    [Fact]
    public void ChatMessageReceived_NonTaskType_DoesNotFireTaskStatusChanged()
    {
        var watcher = new GameLogWatcher();
        var fired = false;
        watcher.TaskStatusChanged += (_, _) => fired = true;

        // type 1 = PlayerMessage, outside the [10,12] task-status range.
        var line = TimestampPrefix + "Got notification | ChatMessageReceived\n" +
                   "{\n\"message\": {\"type\": 1, \"templateId\": \"abc 0\"}\n}\n";
        watcher.ProcessChunk(line, isApplicationLog: false);

        Assert.False(fired);
    }

    [Fact]
    public void TemplateIdWithMultipleSpaceTokens_TakesFirstTokenAsTaskId()
    {
        var watcher = new GameLogWatcher();
        TaskStatusChangedEventArgs? received = null;
        watcher.TaskStatusChanged += (_, e) => received = e;

        var line = TimestampPrefix + "Got notification | ChatMessageReceived\n" +
                   "{\n\"message\": {\"type\": 12, \"templateId\": \"questGuid123 0\"}\n}\n";
        watcher.ProcessChunk(line, isApplicationLog: false);

        Assert.Equal("questGuid123", received!.TaskId);
    }

    [Fact]
    public void MultipleLinesInOneChunk_AllProcessed()
    {
        var watcher = new GameLogWatcher();
        var startingFired = false;
        var startedFired = false;
        watcher.RaidStarting += (_, _) => startingFired = true;
        watcher.RaidStarted += (_, _) => startedFired = true;

        var chunk = TimestampPrefix + "application|GameStarting\n" +
                    TimestampPrefix + "application|GameStarted\n";
        watcher.ProcessChunk(chunk, isApplicationLog: true);

        Assert.True(startingFired);
        Assert.True(startedFired);
    }

    [Fact]
    public void UnrelatedApplicationLine_DoesNotThrowOrFireAnyEvent()
    {
        var watcher = new GameLogWatcher();
        var anyFired = false;
        watcher.MapLoading += (_, _) => anyFired = true;
        watcher.MapLoaded += (_, _) => anyFired = true;
        watcher.RaidStarting += (_, _) => anyFired = true;
        watcher.RaidStarted += (_, _) => anyFired = true;

        watcher.ProcessChunk(TimestampPrefix + "application|SomeUnrelatedTraceLine value=42\n", isApplicationLog: true);

        Assert.False(anyFired);
    }
}
