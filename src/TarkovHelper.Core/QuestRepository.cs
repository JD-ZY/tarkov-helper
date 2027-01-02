using System.Text.Json;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Logs;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// Caches tarkov.dev task data locally so the app remains usable offline
// (and so the flaky/rate-limited API only needs to be hit occasionally),
// and persists which tasks the player has marked complete separately from
// the API data, since completion is local-only state.
public class QuestRepository
{
    // Bump whenever QuestTask/TaskObjective's shape changes in a way that
    // adds fields old cached JSON won't have - System.Text.Json silently
    // deserializes missing fields as their default (e.g. empty list) rather
    // than erroring, so a stale cache doesn't fail, it just quietly omits
    // the new data (e.g. objective Zones went missing this way once
    // already, making map objective markers appear broken when the real
    // cause was cached data older than the feature that reads it).
    // v3: TarkovDevClient's GraphQL query never requested zones/
    // possibleLocations at all (only the JSON fallback client did), so
    // every GraphQL-sourced cache had empty Zones on every objective -
    // bumping forces a refetch now that the query and parsing include them.
    // v4: JsonTarkovDevClient's ParseTasks never populated QuestTask.Map at
    // all (JsonTaskDto didn't even declare a "map" property, so
    // System.Text.Json silently dropped the real per-task map ID from the
    // raw JSON) - every task showed "Any map" in the quest grid regardless
    // of its real map. Bumping forces a refetch now that Map is parsed.
    // v5: the GraphQL client never aliased "night-factory"/"ground-zero-21"/
    // "ground-zero-tutorial" zone map names to their base map
    // ("factory"/"ground-zero"), so 31 real quests' objective zones were
    // cached under names that never matched ObjectiveMarkerFactory's map
    // filter and their markers never rendered. (That client is gone now -
    // api.tarkov.dev/graphql was retired and answers HTTP 410 - but its old
    // caches may still be on disk.)
    // v6: added objective maps, required keys and marker items, trader level
    // requirements and faction, for the raid plan and keep list.
    // v8: added rewards, and heights for telling floors apart.
    // v9: added weapon builds, what makes a quest fail, pictures and Kappa.
    private const int CacheSchemaVersion = 11;

    private readonly JsonTarkovDevClient _client;
    private readonly string _appDataFolder;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    // The cache is megabytes and nobody reads it, unlike the progress files.
    private static readonly JsonSerializerOptions CacheJsonOptions = new()
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private class CacheEnvelope
    {
        public int SchemaVersion { get; set; }
        public List<QuestTask> Tasks { get; set; } = new();
    }

    public QuestRepository(JsonTarkovDevClient client, string appDataFolder)
    {
        _client = client;
        _appDataFolder = appDataFolder;
        Directory.CreateDirectory(appDataFolder);
    }

    // File names are mode-scoped (e.g. "tasks-cache-pve.json" vs
    // "tasks-cache.json") rather than sharing one set of files across modes.
    // This matters for more than just the task cache: PvE and PvP use
    // entirely separate in-game characters with independent quest progress
    // (verified: EFT's own mode-select flow describes PvE as having "its
    // own stash, economy, tasks, and progress") - a single shared
    // quest-progress.json would incorrectly mark a quest complete in PvP
    // because it was finished on the PvE character, or vice versa. The same
    // goes for permanent vs seasonal PvP. Regular keeps the original
    // unsuffixed filenames so existing installs don't lose
    // previously-tracked progress on upgrade.
    private string CacheFilePath(GameMode mode) =>
        Path.Combine(_appDataFolder, $"tasks-cache{ModeFiles.Suffix(mode)}.json");

    private string ProgressFilePath(GameMode mode) =>
        Path.Combine(_appDataFolder, $"quest-progress{ModeFiles.Suffix(mode)}.json");

    private string ActiveFilePath(GameMode mode) =>
        Path.Combine(_appDataFolder, $"active-quests{ModeFiles.Suffix(mode)}.json");

    // Finished steps of each quest: quest ID -> objective IDs. Kept per quest
    // because a few objective IDs appear in more than one.
    private string StepsFilePath(GameMode mode) =>
        Path.Combine(_appDataFolder, $"quest-steps{ModeFiles.Suffix(mode)}.json");

    // When each mode's current character was created, as far as we've seen.
    private string CharactersFilePath => Path.Combine(_appDataFolder, "characters.json");

    // mode is deliberately a required parameter here and on every progress
    // method below. It used to default to Regular, which hid a real bug: the
    // quest grid's "Done" checkbox forgot to pass it, so ticking off a PvE
    // quest silently saved to the PvP character's progress instead.
    public async Task<List<QuestTask>> LoadTasksAsync(GameMode mode, bool forceRefresh = false, CancellationToken ct = default)
    {
        var tasks = await JsonCache.LoadAsync(
            CacheFilePath(mode),
            forceRefresh,
            async token => JsonSerializer.Serialize(
                new CacheEnvelope { SchemaVersion = CacheSchemaVersion, Tasks = await _client.GetTasksAsync(mode, token) },
                CacheJsonOptions),
            ParseCache,
            ct);

        var isUntarSeason = UntarSeason.IsOn(mode, DateTime.UtcNow);
        if (isUntarSeason)
        {
            UntarSeason.AddQuestsTo(tasks);
        }
        ApplyLocalProgress(tasks, mode);
        if (isUntarSeason)
        {
            UntarSeason.RemoveUnhelpfulQuests(tasks);
        }
        return tasks;
    }

    // A schema-mismatched or unversioned (pre-envelope) cache is treated as
    // absent, forcing a live re-fetch.
    private static List<QuestTask>? ParseCache(string json)
    {
        var envelope = JsonSerializer.Deserialize<CacheEnvelope>(json);
        return envelope?.SchemaVersion == CacheSchemaVersion && envelope.Tasks.Count > 0 ? envelope.Tasks : null;
    }

    private void ApplyLocalProgress(List<QuestTask> tasks, GameMode mode)
    {
        var completedIds = LoadIdSet(ProgressFilePath(mode));
        var activeIds = LoadIdSet(ActiveFilePath(mode));
        var steps = LoadSteps(mode);
        foreach (var task in tasks)
        {
            if (task.Id is not null)
            {
                var id = QuestIds.Known(task.Id);
                task.IsComplete = completedIds.Contains(id);
                task.IsActive = activeIds.Contains(id);

                var doneSteps = steps.GetValueOrDefault(id);
                foreach (var objective in task.Objectives)
                {
                    objective.IsComplete = objective.Id is not null && doneSteps?.Contains(objective.Id) == true;
                }
            }
        }
    }

    public void SetObjectivesComplete(
        string taskId, IEnumerable<(string ObjectiveId, bool IsComplete)> objectives, GameMode mode)
    {
        taskId = QuestIds.Known(taskId);
        var steps = LoadSteps(mode);
        var doneSteps = steps.GetValueOrDefault(taskId) ?? new HashSet<string>();
        foreach (var (objectiveId, isComplete) in objectives)
        {
            if (isComplete)
            {
                doneSteps.Add(objectiveId);
            }
            else
            {
                doneSteps.Remove(objectiveId);
            }
        }

        steps[taskId] = doneSteps;
        SaveSteps(steps, mode);
    }

    private void ClearObjectives(string taskId, GameMode mode)
    {
        var steps = LoadSteps(mode);
        if (steps.Remove(taskId))
        {
            SaveSteps(steps, mode);
        }
    }

    private Dictionary<string, HashSet<string>> LoadSteps(GameMode mode)
    {
        try
        {
            return File.Exists(StepsFilePath(mode))
                ? JsonSerializer.Deserialize<Dictionary<string, HashSet<string>>>(File.ReadAllText(StepsFilePath(mode))) ?? new()
                : new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    private void SaveSteps(Dictionary<string, HashSet<string>> steps, GameMode mode) =>
        File.WriteAllText(StepsFilePath(mode), JsonSerializer.Serialize(steps, JsonOptions));

    // Locally-tracked active quests (from EFT's own logs) can outrun
    // tarkov.dev's dataset - a brand-new quest's log-reported task ID is
    // real (verified: MongoDB ObjectIds embed a creation timestamp, and a
    // real user's "phantom" active quest IDs decoded to a date after
    // tarkov.dev's last data refresh), it's just not in tarkov.dev's tasks
    // list yet. Such an ID has no QuestTask to attach IsActive to, so it
    // silently never appears anywhere in the UI - this lets callers detect
    // that gap and say something honest ("N active quests not yet in
    // tarkov.dev's data") instead of just dropping them with no trace.
    public int CountActiveIdsMissingFrom(IEnumerable<QuestTask> tasks, GameMode mode)
    {
        var activeIds = LoadIdSet(ActiveFilePath(mode));
        var knownIds = tasks.Select(t => t.Id).OfType<string>().Select(QuestIds.Known).ToHashSet();
        return activeIds.Count(id => !knownIds.Contains(id));
    }

    private static HashSet<string> LoadIdSet(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return new HashSet<string>();
        }

        try
        {
            var json = File.ReadAllText(filePath);
            return (JsonSerializer.Deserialize<HashSet<string>>(json) ?? new HashSet<string>()).Select(QuestIds.Known).ToHashSet();
        }
        catch (JsonException)
        {
            return new HashSet<string>();
        }
    }

    public void SetTaskComplete(string taskId, bool isComplete, GameMode mode)
    {
        taskId = QuestIds.Known(taskId);
        var progressFilePath = ProgressFilePath(mode);
        var completedIds = LoadIdSet(progressFilePath);
        if (isComplete)
        {
            completedIds.Add(taskId);
        }
        else
        {
            completedIds.Remove(taskId);
        }

        SaveIdSet(progressFilePath, completedIds);

        // Completing a quest implies it's no longer active.
        if (isComplete)
        {
            SetTaskActive(taskId, false, mode);
        }
    }

    public void SetTaskActive(string taskId, bool isActive, GameMode mode)
    {
        taskId = QuestIds.Known(taskId);
        var activeFilePath = ActiveFilePath(mode);
        var activeIds = LoadIdSet(activeFilePath);
        if (isActive)
        {
            activeIds.Add(taskId);

            // Starting a quest implies it isn't complete (e.g. a repeatable
            // quest accepted again) - otherwise it would stay hidden.
            var completedIds = LoadIdSet(ProgressFilePath(mode));
            if (completedIds.Remove(taskId))
            {
                SaveIdSet(ProgressFilePath(mode), completedIds);
            }

            // Also covers a failed quest being taken again.
            ClearObjectives(taskId, mode);
        }
        else
        {
            activeIds.Remove(taskId);
        }

        SaveIdSet(activeFilePath, activeIds);
    }

    private static void SaveIdSet(string filePath, HashSet<string> ids) =>
        File.WriteAllText(filePath, JsonSerializer.Serialize(ids, JsonOptions));

    // Brings saved progress in line with everything ReplayHistory found in
    // EFT's logs. Run once at startup, before quests are loaded.
    public void SyncWithLogs(
        IReadOnlyCollection<TaskStatusChangedEventArgs> questEvents,
        IReadOnlyCollection<CharacterCreatedEventArgs> charactersCreated)
    {
        SplitSharedPvpProgress(questEvents);

        // Only each mode's latest character matters - the ones before it are gone.
        foreach (var character in charactersCreated.GroupBy(c => c.Mode).Select(g => g.MaxBy(c => c.Time)!))
        {
            StartNewCharacter(character.Mode, character.Time);
        }

        var characterTimes = LoadCharacterTimes();
        foreach (var modeEvents in questEvents.GroupBy(e => e.Mode))
        {
            // Events from before the current character existed are about a
            // previous one. EFT keeps old logs, so they turn up every launch.
            var createdAt = characterTimes.GetValueOrDefault(modeEvents.Key);
            ApplyStatusHistory(
                modeEvents.Where(e => e.Time >= createdAt).Select(e => (e.TaskId, e.Status)), modeEvents.Key);
        }
    }

    // Clears a mode's progress because the player now has a fresh character
    // there (wipe or new season). Returns false if this character was already
    // known, so seeing it again in the logs doesn't clear anything twice.
    //
    // Real bug this fixes: progress used to pile up across characters, so
    // after a new season the list still showed last season's quests, and
    // quests being done again were hidden as already complete.
    public bool StartNewCharacter(GameMode mode, DateTime createdAt)
    {
        var characterTimes = LoadCharacterTimes();
        if (characterTimes.TryGetValue(mode, out var knownCreatedAt) && createdAt <= knownCreatedAt)
        {
            return false;
        }

        ModeFiles.BackUp(ProgressFilePath(mode), createdAt);
        ModeFiles.BackUp(ActiveFilePath(mode), createdAt);
        ModeFiles.BackUp(StepsFilePath(mode), createdAt);
        File.Delete(StepsFilePath(mode));
        SaveIdSet(ProgressFilePath(mode), new HashSet<string>());
        SaveIdSet(ActiveFilePath(mode), new HashSet<string>());

        characterTimes[mode] = createdAt;
        File.WriteAllText(CharactersFilePath, JsonSerializer.Serialize(characterTimes, JsonOptions));
        return true;
    }

    // One-time upgrade: permanent and seasonal PvP used to share one set of
    // files. Seasonal starts from a copy of them, and quests the logs only
    // ever show on the seasonal character are taken out of the permanent one.
    private void SplitSharedPvpProgress(IEnumerable<TaskStatusChangedEventArgs> questEvents)
    {
        if (File.Exists(ProgressFilePath(GameMode.PvpSeason)) || File.Exists(ActiveFilePath(GameMode.PvpSeason)))
        {
            return;
        }

        var events = questEvents.ToList();
        var seasonOnlyIds = events.Where(e => e.Mode == GameMode.PvpSeason).Select(e => e.TaskId)
            .Except(events.Where(e => e.Mode == GameMode.Regular).Select(e => e.TaskId))
            .ToHashSet();

        foreach (var pathFor in new Func<GameMode, string>[] { ProgressFilePath, ActiveFilePath })
        {
            var ids = LoadIdSet(pathFor(GameMode.Regular));
            SaveIdSet(pathFor(GameMode.PvpSeason), ids);

            if (ids.Overlaps(seasonOnlyIds))
            {
                ModeFiles.BackUp(pathFor(GameMode.Regular), DateTime.Now);
                SaveIdSet(pathFor(GameMode.Regular), ids.Except(seasonOnlyIds).ToHashSet());
            }
        }
    }

    private Dictionary<GameMode, DateTime> LoadCharacterTimes()
    {
        try
        {
            return File.Exists(CharactersFilePath)
                ? JsonSerializer.Deserialize<Dictionary<GameMode, DateTime>>(File.ReadAllText(CharactersFilePath)) ?? new()
                : new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    // Applies many status transitions (e.g. from GameLogWatcher.ReplayHistory,
    // which can fire hundreds of events for a long quest history) in memory,
    // then writes each output file exactly once - SetTaskComplete/SetTaskActive
    // each do a full read+write per call, which would otherwise mean hundreds
    // of redundant file round-trips for a single startup replay.
    public void ApplyStatusHistory(IEnumerable<(string TaskId, QuestTaskStatus Status)> transitions, GameMode mode)
    {
        var progressFilePath = ProgressFilePath(mode);
        var activeFilePath = ActiveFilePath(mode);
        var completedIds = LoadIdSet(progressFilePath);
        var activeIds = LoadIdSet(activeFilePath);
        var completedBefore = completedIds.ToHashSet();

        var finishedInHistory = new HashSet<string>();

        foreach (var (loggedId, status) in transitions)
        {
            var taskId = QuestIds.Known(loggedId);
            switch (status)
            {
                case QuestTaskStatus.Started:
                    activeIds.Add(taskId);

                    // Finished then accepted again. Only undone when the logs
                    // themselves show it finished first, so a quest ticked
                    // off by hand isn't unticked on every launch.
                    if (finishedInHistory.Remove(taskId))
                    {
                        completedIds.Remove(taskId);
                    }
                    break;
                case QuestTaskStatus.Finished:
                    finishedInHistory.Add(taskId);
                    completedIds.Add(taskId);
                    activeIds.Remove(taskId);
                    break;
                case QuestTaskStatus.Failed:
                    activeIds.Remove(taskId);
                    break;
            }
        }

        SaveIdSet(progressFilePath, completedIds);
        SaveIdSet(activeFilePath, activeIds);

        // Accepted again while this app was closed. Compared with what was
        // saved, not with the history alone: the same history is replayed on
        // every launch, and steps ticked since then have to survive that.
        foreach (var taskId in completedBefore.Except(completedIds))
        {
            ClearObjectives(taskId, mode);
        }
    }
}
