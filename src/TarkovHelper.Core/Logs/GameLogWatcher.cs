using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.Logs;

// Watches EFT's application.log and notifications.log for the raid/quest
// status transitions TarkovMonitor exposes. Per verified research, the
// game's own logs only surface whole-task status transitions (accepted /
// failed / finished) via notifications.log's ChatMessageReceived JSON
// payload - there is no per-objective progress event.
public sealed class GameLogWatcher : IDisposable
{
    // Verbatim from TarkovMonitor's logPattern. The json group matches
    // non-greedily up to the first line starting with '}', so it silently
    // truncates if the payload is pretty-printed with a nested object's
    // closing brace alone on its own line before the real end. TarkovMonitor
    // parses UserMatchOver/ChatMessageReceived JSON with this same pattern
    // in production, so EFT's actual log JSON must be flat/single-line for
    // these events - if that ever changes, this regex needs revisiting.
    private static readonly Regex LogLinePattern = new(
        @"(?<date>^\d{4}-\d{2}-\d{2}) (?<time>\d{2}:\d{2}:\d{2}\.\d{3})(?<tzoffset> [+-]\d{2}:\d{2})?\|(?<message>.+$)\s*(?<json>^\{[\s\S]+?^\})?",
        RegexOptions.Multiline | RegexOptions.Compiled);

    private static readonly Regex EntryStartPattern = new(
        @"^\d{4}-\d{2}-\d{2} \d{2}:", RegexOptions.Multiline | RegexOptions.RightToLeft | RegexOptions.Compiled);

    private static readonly Regex ScenePathPattern = new(
        @"scene preset path:(?<scenePath>maps\/[a-zA-Z0-9_]+\.bundle) rcid:(?<rcid>[a-zA-Z0-9_]+)\.scenespreset\.asset",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex MatchFoundLocationPattern = new(
        @"Location: (?<map>[^,]+)", RegexOptions.Compiled);

    private static readonly Regex MatchFoundRaidIdPattern = new(
        @"shortId: (?<raidId>[A-Z0-9]{6})", RegexOptions.Compiled);

    // The PMC's ID, logged when the game starts or the mode is switched. A
    // Scav has an ID of its own, one off from it, so a raid with a different
    // ID is a Scav raid.
    private static readonly Regex SelectedProfilePattern = new(
        @"Select(ed)?Profile\w* ProfileId:\s*(?<id>[0-9a-f]{24})", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex RaidProfilePattern = new(
        @"Profileid: (?<id>[0-9a-f]{24})", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // backend.log records the game's web requests. Creating a character is
    // the only thing that calls profile/create, and the host says which mode
    // it was for. This is the only reliable sign of a wipe or new season: the
    // profile ID stays the same (verified against real logs where a seasonal
    // character was recreated).
    private static readonly Regex CharacterCreatedPattern = new(
        @"^(?<time>\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3})[^\n]*<--- Response[^\n]*//gw-(?<mode>pve|pvp-season|pvp)\.[^\n]*/client/game/profile/create\b",
        RegexOptions.Multiline | RegexOptions.Compiled);

    private static readonly TimeSpan SessionCheckInterval = TimeSpan.FromSeconds(5);

    private LogFileTailer? _applicationTailer;
    private LogFileTailer? _notificationsTailer;
    private LogFileTailer? _backendTailer;

    // Guards the tailers and the session fields below, which the session
    // timer's thread-pool thread and the caller's Start/Dispose both touch.
    private readonly object _sessionLock = new();
    private Timer? _sessionTimer;
    private string? _logsRootOverride;
    private string? _sessionFolder;
    private DateTime _sessionTimestamp;
    private bool _disposed;

    // Set from the "scene preset path:..." line
    // and cleared once MapLoaded actually fires for it - lets PvE/Practice
    // raids (verified against a real PvE application.log: the whole
    // "TRACE-NetworkGameCreate profileStatus, Location: ..., RaidMode: ...
    // shortId: ..." line that regular PvP raids emit is simply absent -
    // PvE logs "TRACE-NetworkGameMatching" instead and never emits that
    // line at all) still get a MapLoaded event, using the scene as the map
    // once GameStarted confirms the raid actually began.
    private string? _pendingMapNameId;
    private bool _mapLoadedFiredForPendingMap;
    private GameMode? _currentGameMode;
    private string? _pmcProfileId;

    // GameStarting is the countdown before a raid. Scavs don't get one, but
    // neither does a PMC who rejoins a raid or gets there late (8 of 214 real
    // raids), so it only decides when the profile ID wasn't logged.
    private bool _hasCountdown;
    private bool? _isScavByProfile;

    // From the scene line until the raid starts or is called off.
    private bool _isMapLoading;

    // The start of a notification the game was still writing.
    private string _unfinishedNotification = string.Empty;

    // True only while ReplayHistory is processing a past session's
    // application.log to recover that session's mode (see ReplayHistory).
    // Suppresses MapLoading/MapLoaded/RaidStarting/RaidStarted/
    // GameModeChanged during replay - those are meant to reflect what's
    // happening in the CURRENT live session, and every subscriber
    // (MainWindow's raid-status text, the map window, the quest-reload-on-
    // mode-change handler) is already wired up before ReplayHistory runs.
    // Firing them for years-old historical sessions would spam stale map/
    // raid state and trigger spurious quest reloads before the real live
    // session is even attached. TaskStatusChanged is NOT suppressed - quest
    // history replay is the entire point of this method.
    private bool _isReplaying;

    public event EventHandler<MapLoadingEventArgs>? MapLoading;
    public event EventHandler<MapLoadedEventArgs>? MapLoaded;

    // The player backed out, or the game was closed, before the raid began.
    public event EventHandler? MapLoadingCancelled;
    public event EventHandler? RaidStarting;
    public event EventHandler<RaidStartedEventArgs>? RaidStarted;
    public event EventHandler<RaidExitedEventArgs>? RaidExited;

    // Between GameStarted and the end of that raid.
    private bool _isRaidActive;
    public event EventHandler<TaskStatusChangedEventArgs>? TaskStatusChanged;
    public event EventHandler<GameModeChangedEventArgs>? GameModeChanged;

    // Like TaskStatusChanged, also raised during ReplayHistory.
    public event EventHandler<CharacterCreatedEventArgs>? CharacterCreated;

    // The most recently observed session mode, or null if no "Session
    // mode: ..." line has been seen yet this run (e.g. attaching mid-raid
    // to a log that already scrolled past it). Exposed so a caller that
    // starts watching after the fact - or wants an initial value before the
    // first live line arrives - isn't stuck with no mode information.
    public GameMode? CurrentGameMode => _currentGameMode;

    // The mode of the newest session ReplayHistory saw, i.e. what the player
    // is playing now or played last - the best starting guess before the live
    // logs have been read.
    public GameMode? LastReplayedGameMode { get; private set; }

    // Scans every retained session log folder (oldest to newest) and
    // replays TaskStatusChanged events synchronously, so callers can
    // bootstrap the player's true current quest state (active/completed)
    // before live watching begins - EFT keeps no separate save file for
    // this, only rolling per-session logs, so history has to be recovered
    // by re-reading old sessions (same approach as TarkovMonitor's "read
    // past logs" feature). Returns the number of session folders scanned.
    public int ReplayHistory(string? logsRootOverride = null)
    {
        var logsRoot = logsRootOverride ?? LogPathResolver.GetDefaultLogsFolder();
        if (logsRoot is null)
        {
            return 0;
        }

        var sessions = LogPathResolver.GetAllSessionFoldersChronological(logsRoot);
        _isReplaying = true;
        try
        {
            foreach (var (folder, _) in sessions)
            {
                // Each session folder has its own application.log, and each
                // session can genuinely be a different mode than the last
                // (the player can queue PvE one raid and PvP the next) -
                // process this session's application.log FIRST so
                // _currentGameMode reflects that session's actual mode
                // before its notifications.log's quest events are replayed
                // below and tagged with it. Without this, ALL replayed
                // history would be tagged with whichever mode happened to
                // be live when Start() last set _currentGameMode (or
                // Regular, if none ever had), silently misattributing PvE
                // quest progress to PvP or vice versa for every session
                // except whichever is currently live.
                ReplayFile(folder, "application.log", text => ProcessChunk(text, isApplicationLog: true));
                ReplayFile(folder, "notifications.log", text => ProcessChunk(text, isApplicationLog: false));
                ReplayFile(folder, BackendLogName, ProcessBackendChunk);
            }
        }
        finally
        {
            // Replay walks historical sessions and, as a side effect of
            // recovering each one's mode to tag its quest events correctly,
            // leaves _currentGameMode set to whatever the MOST RECENT past
            // session's mode was. If that happens to already equal the
            // current live session's mode, the live "Session mode: ..."
            // line processed once Start() begins tailing would look like
            // "no change" and never fire GameModeChanged - so MainWindow's
            // _currentGameMode (which starts at Regular and only updates
            // via that event) would never learn the real mode, silently
            // leaving quest data on the wrong mode all session. Resetting
            // to null here forces the live tailer's first mode line, always,
            // to be treated as a genuine change and reported.
            LastReplayedGameMode = _currentGameMode;
            _currentGameMode = null;
            _isRaidActive = false;
            _isMapLoading = false;
            _isReplaying = false;
        }

        return sessions.Count;
    }

    private void ReplayFile(string folder, string logName, Action<string> process)
    {
        try
        {
            if (FindLogFile(folder, logName) is { } path)
            {
                process(ReadAllTextShared(path));
                _unfinishedNotification = string.Empty;
            }
        }
        catch (IOException)
        {
            // File may be locked/mid-write for the current session; skip it.
        }
    }

    private static string ReadAllTextShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    // Begins tailing the newest session's logs, and keeps checking for a
    // newer one. Returns false if there's nothing to tail yet, which is not
    // final - tailing begins on its own once EFT creates its logs.
    //
    // Real bug the repeated check fixes: EFT creates a new log folder each
    // time it launches, and this used to pick a folder once and never look
    // again. Opening this app before EFT (or restarting EFT) meant watching a
    // dead session's logs, so raid, map and quest tracking did nothing until
    // this app was restarted too.
    public bool Start(string? logsRootOverride = null)
    {
        lock (_sessionLock)
        {
            _logsRootOverride = logsRootOverride;

            // Quest events and character creations already in this session's
            // logs were covered by ReplayHistory, so only follow new ones.
            AttachToNewestSession(skipReplayedContent: true);
            _sessionTimer = new Timer(_ => CheckForNewSession(), null, SessionCheckInterval, SessionCheckInterval);

            return _applicationTailer is not null || _notificationsTailer is not null;
        }
    }

    // Internal (not private) so tests don't have to wait on the timer.
    internal void CheckForNewSession()
    {
        // Skip this check if the previous one is still running.
        if (!Monitor.TryEnter(_sessionLock))
        {
            return;
        }

        try
        {
            if (!_disposed)
            {
                // Files that appeared after Start were never replayed, so
                // they have to be read from the beginning.
                AttachToNewestSession(skipReplayedContent: false);
            }
        }
        finally
        {
            Monitor.Exit(_sessionLock);
        }
    }

    private void AttachToNewestSession(bool skipReplayedContent)
    {
        try
        {
            var logsRoot = _logsRootOverride ?? LogPathResolver.GetDefaultLogsFolder();
            if (logsRoot is null)
            {
                return;
            }

            // Strictly newer only: if the current folder gets deleted, the
            // newest one left is an older session that must not be re-read.
            var sessions = LogPathResolver.GetAllSessionFoldersChronological(logsRoot);
            if (sessions.Count > 0 && (_sessionFolder is null || sessions[^1].Timestamp > _sessionTimestamp))
            {
                DisposeTailers();
                (_sessionFolder, _sessionTimestamp) = sessions[^1];
                _pendingMapNameId = null;
                _mapLoadedFiredForPendingMap = false;
                _unfinishedNotification = string.Empty;
            }

            if (_sessionFolder is null || !Directory.Exists(_sessionFolder))
            {
                return;
            }

            // Each log is attached separately since EFT creates the folder
            // first and the files in it some time after.
            if (_applicationTailer is null && FindLogFile(_sessionFolder, "application.log") is { } applicationLog)
            {
                // application.log is read from the start (skipExistingContent:
                // false) to recover current profile/raid state on attach.
                _applicationTailer = StartTailer(
                    applicationLog, skipExistingContent: false, text => ProcessChunk(text, isApplicationLog: true));
            }

            if (_notificationsTailer is null && FindLogFile(_sessionFolder, "notifications.log") is { } notificationsLog)
            {
                _notificationsTailer = StartTailer(
                    notificationsLog, skipReplayedContent, text => ProcessChunk(text, isApplicationLog: false));
            }

            if (_backendTailer is null && FindLogFile(_sessionFolder, BackendLogName) is { } backendLog)
            {
                _backendTailer = StartTailer(backendLog, skipReplayedContent, ProcessBackendChunk);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Folder may be mid-creation or briefly locked; retry next check.
        }
    }

    private LogFileTailer StartTailer(string path, bool skipExistingContent, Action<string> process)
    {
        var tailer = new LogFileTailer(path, TimeSpan.FromSeconds(5), skipExistingContent);
        tailer.NewLogData += (_, text) => process(text);
        tailer.Start();
        return tailer;
    }

    // "backend_0" rather than "backend" so it can't match the separate
    // backend_queue_000.log.
    private const string BackendLogName = "backend_0";

    private static string? FindLogFile(string sessionFolder, string suffix)
    {
        return Directory.EnumerateFiles(sessionFolder, "*.log", SearchOption.AllDirectories)
            .FirstOrDefault(f => Path.GetFileName(f).Contains(suffix.Replace(".log", "")));
    }

    // Internal (not private) so tests can feed synthetic log text directly
    // without needing real files on disk or EFT installed.
    internal void ProcessChunk(string text, bool isApplicationLog)
    {
        if (!isApplicationLog)
        {
            text = WithoutUnfinishedNotification(_unfinishedNotification + text);
        }

        foreach (Match match in LogLinePattern.Matches(text))
        {
            var message = match.Groups["message"].Value;
            var json = match.Groups["json"].Success ? match.Groups["json"].Value : null;

            var time = ParseLogTime($"{match.Groups["date"].Value} {match.Groups["time"].Value}");

            if (isApplicationLog)
            {
                HandleApplicationLine(message, time);
            }
            else
            {
                HandleNotificationLine(message, json, time);
            }
        }
    }

    // A notification is a line followed by many lines of JSON. Real bug this
    // fixes: reading the file while the game was in the middle of writing one
    // lost it, so an accepted quest didn't show up until the next launch.
    private string WithoutUnfinishedNotification(string text)
    {
        _unfinishedNotification = string.Empty;
        var last = EntryStartPattern.Match(text);
        if (last.Success)
        {
            var entry = text[last.Index..];
            if (entry.Contains("Got notification |") && !entry.Contains("\n}"))
            {
                _unfinishedNotification = entry;
                return text[..last.Index];
            }
        }

        return text;
    }

    internal void ProcessBackendChunk(string text)
    {
        foreach (Match match in CharacterCreatedPattern.Matches(text))
        {
            CharacterCreated?.Invoke(this, new CharacterCreatedEventArgs
            {
                Time = ParseLogTime(match.Groups["time"].Value),
                Mode = match.Groups["mode"].Value switch
                {
                    "pve" => GameMode.Pve,
                    "pvp-season" => GameMode.PvpSeason,
                    _ => GameMode.Regular,
                },
            });
        }
    }

    private static DateTime ParseLogTime(string text) =>
        DateTime.TryParseExact(text, "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? time
            : default;

    private void HandleApplicationLine(string message, DateTime time)
    {
        if (SelectedProfilePattern.Match(message) is { Success: true } selected)
        {
            _pmcProfileId = selected.Groups["id"].Value;
            return;
        }

        // Verified against a real application.log: EFT logs a line like
        // "application|Session mode: Pve" (also seen: "PvpSeason") once per
        // matchmaking/backend attach - well before the raid's own map/mode
        // lines, and it fires again on returning to the menu and picking a
        // different mode, so this is the one live signal that tracks mode
        // switches within a single running game session without waiting
        // for a raid to actually start.
        if (message.Contains("application|Session mode: "))
        {
            // Only logged in the menus, so a raid that was still going never
            // got an ending - EFT crashed or was closed.
            EndRaid();
            CancelMapLoading();

            var mode = message.Contains("Session mode: Pve", StringComparison.Ordinal) ? GameMode.Pve
                : message.Contains("Session mode: PvpSeason", StringComparison.Ordinal) ? GameMode.PvpSeason
                : GameMode.Regular;

            if (_currentGameMode != mode)
            {
                _currentGameMode = mode;
                if (!_isReplaying)
                {
                    GameModeChanged?.Invoke(this, new GameModeChangedEventArgs { Mode = mode });
                }
            }

            return;
        }

        if (message.Contains("application|scene preset path:"))
        {
            var m = ScenePathPattern.Match(message);
            if (m.Success)
            {
                var scenePath = m.Groups["scenePath"].Value;
                _pendingMapNameId = MapNameResolver.FromScenePath(scenePath) ?? m.Groups["rcid"].Value;
                if (!_isReplaying)
                {
                    MapLoading?.Invoke(this, new MapLoadingEventArgs { ScenePath = scenePath, MapNameId = _pendingMapNameId, Time = time });
                }
                _hasCountdown = false;
                _isScavByProfile = null;
                _isMapLoading = true;
                _mapLoadedFiredForPendingMap = false;
            }
            return;
        }

        if (message.Contains("application|TRACE-NetworkGameCreate profileStatus"))
        {
            var locationMatch = MatchFoundLocationPattern.Match(message);
            var raidIdMatch = MatchFoundRaidIdPattern.Match(message);
            var isOnline = message.Contains("RaidMode: Online");
            var profileMatch = RaidProfilePattern.Match(message);

            _isScavByProfile = profileMatch.Success && _pmcProfileId is not null ? profileMatch.Groups["id"].Value != _pmcProfileId : null;
            _mapLoadedFiredForPendingMap = true;
            if (!_isReplaying)
            {
                MapLoaded?.Invoke(this, new MapLoadedEventArgs
                {
                    MapNameId = locationMatch.Success ? locationMatch.Groups["map"].Value : _pendingMapNameId,
                    IsOnline = isOnline,
                    RaidId = raidIdMatch.Success ? raidIdMatch.Groups["raidId"].Value : null,
                    IsKnownScav = _isScavByProfile == true,
                });
            }
            return;
        }

        if (message.Contains("application|GameStarting"))
        {
            _hasCountdown = true;
            if (!_isReplaying)
            {
                RaidStarting?.Invoke(this, EventArgs.Empty);
            }
            return;
        }

        if (message.Contains("application|GameStarted"))
        {
            // PvE/Practice raids never emit TRACE-NetworkGameCreate, so
            // MapLoaded would otherwise never fire for them - GameStarted
            // always does fire (verified in the real PvE log), so fall
            // back to it here using the map captured off the scene-preset
            // line. IsOnline/RaidId aren't derivable from this line alone
            // (PvE and Practice both skip TRACE-NetworkGameCreate, so
            // there's no way to tell them apart here) - default IsOnline
            // false rather than assert a value that's only correct half
            // the time; MapNameId (the part the map window actually reads)
            // is still correct.
            if (!_mapLoadedFiredForPendingMap && _pendingMapNameId is not null)
            {
                if (!_isReplaying)
                {
                    MapLoaded?.Invoke(this, new MapLoadedEventArgs
                    {
                        MapNameId = _pendingMapNameId,
                        IsOnline = false,
                        RaidId = null,
                    });
                }
                _mapLoadedFiredForPendingMap = true;
            }

            var isScav = _isScavByProfile ?? !_hasCountdown;
            _hasCountdown = false;
            _isScavByProfile = null;
            _isMapLoading = false;
            _isRaidActive = true;
            if (!_isReplaying)
            {
                RaidStarted?.Invoke(this, new RaidStartedEventArgs { IsScav = isScav });
            }
            return;
        }

        if (message.Contains("application|Network game matching cancelled") || message.Contains("application|Network game matching aborted"))
        {
            CancelMapLoading();
            return;
        }

        // The anti-cheat is shut down after every raid, whichever way it
        // ended. The UserMatchOver notification is hardly ever logged any
        // more: 8 of about 200 real raids had one, all of them had this.
        if (message.Contains("application|BEClient exit successfully"))
        {
            EndRaid();
        }
    }

    private void CancelMapLoading()
    {
        if (_isMapLoading)
        {
            _isMapLoading = false;
            if (!_isReplaying)
            {
                MapLoadingCancelled?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    private void EndRaid()
    {
        if (_isRaidActive)
        {
            _isRaidActive = false;
            if (!_isReplaying)
            {
                RaidExited?.Invoke(this, new RaidExitedEventArgs());
            }
        }
    }

    private void HandleNotificationLine(string message, string? json, DateTime time)
    {
        if (json is null)
        {
            return;
        }

        if (message.Contains("Got notification | UserMatchOver"))
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            _isRaidActive = false;
            RaidExited?.Invoke(this, new RaidExitedEventArgs
            {
                Location = root.TryGetProperty("location", out var loc) ? loc.GetString() : null,
                RaidId = root.TryGetProperty("shortId", out var raidId) ? raidId.GetString() : null,
            });
            return;
        }

        if (!message.Contains("Got notification | ChatMessageReceived"))
        {
            return;
        }

        using var chatDoc = JsonDocument.Parse(json);
        if (!chatDoc.RootElement.TryGetProperty("message", out var msgElement))
        {
            return;
        }

        if (!msgElement.TryGetProperty("type", out var typeElement) || !typeElement.TryGetInt32(out var typeValue))
        {
            return;
        }

        // Quest status transitions occupy the range [Started=10, Finished=12].
        if (typeValue < (int)QuestTaskStatus.Started || typeValue > (int)QuestTaskStatus.Finished)
        {
            return;
        }

        if (!msgElement.TryGetProperty("templateId", out var templateIdElement))
        {
            return;
        }

        var templateId = templateIdElement.GetString();
        if (string.IsNullOrEmpty(templateId))
        {
            return;
        }

        // templateId is "<questGuid> <index>", space-delimited.
        var taskId = templateId.Split(' ')[0];

        TaskStatusChanged?.Invoke(this, new TaskStatusChangedEventArgs
        {
            TaskId = taskId,
            Status = (QuestTaskStatus)typeValue,
            Mode = _currentGameMode ?? GameMode.Regular,
            Time = time,
        });
    }

    public void Dispose()
    {
        lock (_sessionLock)
        {
            _disposed = true;
            _sessionTimer?.Dispose();
            DisposeTailers();
        }
    }

    private void DisposeTailers()
    {
        _applicationTailer?.Dispose();
        _applicationTailer = null;
        _notificationsTailer?.Dispose();
        _notificationsTailer = null;
        _backendTailer?.Dispose();
        _backendTailer = null;
    }
}
