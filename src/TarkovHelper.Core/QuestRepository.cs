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
    private const int CacheSchemaVersion = 5;

    private readonly JsonTarkovDevClient _client;
    private readonly string _appDataFolder;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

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
    // because it was finished on the PvE character, or vice versa. Regular
    // keeps the original unsuffixed filenames so existing installs don't
    // lose previously-tracked progress on upgrade.
    private string CacheFilePath(GameMode mode) =>
        Path.Combine(_appDataFolder, mode == GameMode.Pve ? "tasks-cache-pve.json" : "tasks-cache.json");

    private string ProgressFilePath(GameMode mode) =>
        Path.Combine(_appDataFolder, mode == GameMode.Pve ? "quest-progress-pve.json" : "quest-progress.json");

    private string ActiveFilePath(GameMode mode) =>
        Path.Combine(_appDataFolder, mode == GameMode.Pve ? "active-quests-pve.json" : "active-quests.json");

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
                JsonOptions),
            ParseCache,
            ct);

        ApplyLocalProgress(tasks, mode);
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
        foreach (var task in tasks)
        {
            if (task.Id is not null)
            {
                task.IsComplete = completedIds.Contains(task.Id);
                task.IsActive = activeIds.Contains(task.Id);
            }
        }
    }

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
        var knownIds = tasks.Select(t => t.Id).Where(id => id is not null).ToHashSet();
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
            return JsonSerializer.Deserialize<HashSet<string>>(json) ?? new HashSet<string>();
        }
        catch (JsonException)
        {
            return new HashSet<string>();
        }
    }

    public void SetTaskComplete(string taskId, bool isComplete, GameMode mode)
    {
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

        File.WriteAllText(progressFilePath, JsonSerializer.Serialize(completedIds, JsonOptions));

        // Completing a quest implies it's no longer active.
        if (isComplete)
        {
            SetTaskActive(taskId, false, mode);
        }
    }

    public void SetTaskActive(string taskId, bool isActive, GameMode mode)
    {
        var activeFilePath = ActiveFilePath(mode);
        var activeIds = LoadIdSet(activeFilePath);
        if (isActive)
        {
            activeIds.Add(taskId);
        }
        else
        {
            activeIds.Remove(taskId);
        }

        File.WriteAllText(activeFilePath, JsonSerializer.Serialize(activeIds, JsonOptions));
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

        foreach (var (taskId, status) in transitions)
        {
            switch (status)
            {
                case QuestTaskStatus.Started:
                    activeIds.Add(taskId);
                    break;
                case QuestTaskStatus.Finished:
                    completedIds.Add(taskId);
                    activeIds.Remove(taskId);
                    break;
                case QuestTaskStatus.Failed:
                    activeIds.Remove(taskId);
                    break;
            }
        }

        File.WriteAllText(progressFilePath, JsonSerializer.Serialize(completedIds, JsonOptions));
        File.WriteAllText(activeFilePath, JsonSerializer.Serialize(activeIds, JsonOptions));
    }
}
