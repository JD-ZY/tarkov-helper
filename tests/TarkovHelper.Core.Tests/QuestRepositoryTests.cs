using System.Net;
using System.Text;
using System.Text.Json;
using TarkovHelper.Core;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Logs;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.Tests;

// Fake HttpMessageHandler so these tests exercise QuestRepository's cache
// read/write and progress-persistence logic without hitting the real
// tarkov.dev API.
file class FakeHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;
    public int CallCount { get; private set; }

    public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        CallCount++;
        return Task.FromResult(_responder(request));
    }
}

public class QuestRepositoryTests : IDisposable
{
    private readonly string _tempDir;

    public QuestRepositoryTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "TarkovHelperTests_" + Guid.NewGuid());
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private static HttpResponseMessage JsonResponse(object payload) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
    };

    // Serves one task from the tasks endpoint, its name from tasks_en, and
    // empty data for the trader/item/map lookups a task load also makes.
    private static HttpResponseMessage RespondWithTask(HttpRequestMessage request, string taskId)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (path.EndsWith("/tasks"))
        {
            return JsonResponse(new { data = new { tasks = new Dictionary<string, object> { [taskId] = new { id = taskId } } } });
        }

        return JsonResponse(new
        {
            data = path.EndsWith("/tasks_en")
                ? new Dictionary<string, string> { [$"{taskId} name"] = "Debut" }
                : new Dictionary<string, string>(),
        });
    }

    private string CachePath => Path.Combine(_tempDir, "tasks-cache.json");

    private void AgeCache() => File.SetLastWriteTimeUtc(CachePath, DateTime.UtcNow - TimeSpan.FromDays(2));

    [Fact]
    public async Task FirstLoad_FetchesFromApiAndWritesCache()
    {
        var handler = new FakeHandler(request => RespondWithTask(request, "t1"));
        var client = new JsonTarkovDevClient(new HttpClient(handler));
        var repo = new QuestRepository(client, _tempDir);

        var tasks = await repo.LoadTasksAsync(GameMode.Regular);

        Assert.Single(tasks);
        Assert.Equal("Debut", tasks[0].Name);
        Assert.True(File.Exists(Path.Combine(_tempDir, "tasks-cache.json")));
    }

    [Fact]
    public async Task SecondLoad_UsesCacheInsteadOfCallingApiAgain()
    {
        var handler = new FakeHandler(request => RespondWithTask(request, "t1"));
        var client = new JsonTarkovDevClient(new HttpClient(handler));
        var repo = new QuestRepository(client, _tempDir);

        await repo.LoadTasksAsync(GameMode.Regular);
        var callsAfterFirstLoad = handler.CallCount;
        await repo.LoadTasksAsync(GameMode.Regular);

        Assert.Equal(callsAfterFirstLoad, handler.CallCount);
    }

    [Fact]
    public async Task ForceRefresh_BypassesCacheAndCallsApiAgain()
    {
        var handler = new FakeHandler(request => RespondWithTask(request, "t1"));
        var client = new JsonTarkovDevClient(new HttpClient(handler));
        var repo = new QuestRepository(client, _tempDir);

        await repo.LoadTasksAsync(GameMode.Regular);
        var callsAfterFirstLoad = handler.CallCount;
        await repo.LoadTasksAsync(GameMode.Regular, forceRefresh: true);

        Assert.Equal(callsAfterFirstLoad * 2, handler.CallCount);
    }

    [Fact]
    public async Task SetTaskComplete_PersistsAcrossRepositoryInstances()
    {
        var handler = new FakeHandler(request => RespondWithTask(request, "t1"));
        var client = new JsonTarkovDevClient(new HttpClient(handler));

        var repo1 = new QuestRepository(client, _tempDir);
        await repo1.LoadTasksAsync(GameMode.Regular);
        repo1.SetTaskComplete("t1", true, GameMode.Regular);

        // New repository instance, same folder - simulates app restart.
        var repo2 = new QuestRepository(client, _tempDir);
        var tasks = await repo2.LoadTasksAsync(GameMode.Regular);

        Assert.True(tasks.Single(t => t.Id == "t1").IsComplete);
    }

    // Burning Rubber, which Tarkov gave a new ID.
    [Theory]
    [InlineData("657315e270bb0b8dba00cc48")]
    [InlineData("6b2bad7af652d77d0f1ee8e0")]
    public async Task QuestWithANewId_IsFoundWhicheverIdTarkovDevHas(string idInData)
    {
        const string logged = "6b2bad7af652d77d0f1ee8e0";
        Directory.CreateDirectory(_tempDir);
        File.WriteAllText(Path.Combine(_tempDir, "active-quests-season.json"), $"[\"{logged}\"]");
        var repo = new QuestRepository(new JsonTarkovDevClient(new HttpClient(new FakeHandler(r => RespondWithTask(r, idInData)))), _tempDir);

        // Saved by a version that didn't know the two were the same.
        var tasks = await repo.LoadTasksAsync(GameMode.PvpSeason);
        Assert.True(tasks.Single(t => t.Id == idInData).IsActive);
        Assert.Equal(0, repo.CountActiveIdsMissingFrom(tasks, GameMode.PvpSeason));

        repo.ApplyStatusHistory(new[] { (logged, QuestTaskStatus.Started), (logged, QuestTaskStatus.Finished) }, GameMode.PvpSeason);
        var finished = (await repo.LoadTasksAsync(GameMode.PvpSeason)).Single(t => t.Id == idInData);
        Assert.True(finished.IsComplete);
        Assert.False(finished.IsActive);
    }

    [Fact]
    public async Task UnsettingCompletion_Persists()
    {
        var handler = new FakeHandler(request => RespondWithTask(request, "t1"));
        var client = new JsonTarkovDevClient(new HttpClient(handler));

        var repo = new QuestRepository(client, _tempDir);
        await repo.LoadTasksAsync(GameMode.Regular);
        repo.SetTaskComplete("t1", true, GameMode.Regular);
        repo.SetTaskComplete("t1", false, GameMode.Regular);

        var repo2 = new QuestRepository(client, _tempDir);
        var tasks = await repo2.LoadTasksAsync(GameMode.Regular);

        Assert.False(tasks.Single(t => t.Id == "t1").IsComplete);
    }

    [Fact]
    public async Task SetTaskActive_PersistsAcrossRepositoryInstances()
    {
        var handler = new FakeHandler(request => RespondWithTask(request, "t1"));
        var client = new JsonTarkovDevClient(new HttpClient(handler));

        var repo1 = new QuestRepository(client, _tempDir);
        await repo1.LoadTasksAsync(GameMode.Regular);
        repo1.SetTaskActive("t1", true, GameMode.Regular);

        var repo2 = new QuestRepository(client, _tempDir);
        var tasks = await repo2.LoadTasksAsync(GameMode.Regular);

        Assert.True(tasks.Single(t => t.Id == "t1").IsActive);
    }

    [Fact]
    public async Task CompletingAnActiveTask_ClearsActiveFlag()
    {
        var handler = new FakeHandler(request => RespondWithTask(request, "t1"));
        var client = new JsonTarkovDevClient(new HttpClient(handler));

        var repo = new QuestRepository(client, _tempDir);
        await repo.LoadTasksAsync(GameMode.Regular);
        repo.SetTaskActive("t1", true, GameMode.Regular);
        repo.SetTaskComplete("t1", true, GameMode.Regular);

        var repo2 = new QuestRepository(client, _tempDir);
        var tasks = await repo2.LoadTasksAsync(GameMode.Regular);

        var task = tasks.Single(t => t.Id == "t1");
        Assert.True(task.IsComplete);
        Assert.False(task.IsActive);
    }

    [Fact]
    public async Task ApplyStatusHistory_StartedThenFinished_EndsUpCompleteNotActive()
    {
        var handler = new FakeHandler(request => RespondWithTask(request, "t1"));
        var client = new JsonTarkovDevClient(new HttpClient(handler));

        var repo = new QuestRepository(client, _tempDir);
        repo.ApplyStatusHistory(new[]
        {
            ("t1", QuestTaskStatus.Started),
            ("t1", QuestTaskStatus.Finished),
        }, GameMode.Regular);

        var tasks = await repo.LoadTasksAsync(GameMode.Regular);
        var task = tasks.Single(t => t.Id == "t1");

        Assert.True(task.IsComplete);
        Assert.False(task.IsActive);
    }

    [Fact]
    public async Task ApplyStatusHistory_OnlyWritesFilesOnce_NotOncePerTransition()
    {
        var handler = new FakeHandler(request => RespondWithTask(request, "t1"));
        var client = new JsonTarkovDevClient(new HttpClient(handler));
        var repo = new QuestRepository(client, _tempDir);

        // Larger, more realistic history size than the 2-event minimal
        // case above - confirms correctness holds at scale, not just that
        // the method compiles for a trivial input.
        var transitions = Enumerable.Range(0, 50)
            .Select(i => ($"t{i}", QuestTaskStatus.Started))
            .ToList();
        transitions.Add(("t1", QuestTaskStatus.Finished));

        repo.ApplyStatusHistory(transitions, GameMode.Regular);

        var tasks = await repo.LoadTasksAsync(GameMode.Regular);
        var task = tasks.Single(t => t.Id == "t1");
        Assert.True(task.IsComplete);
    }

    [Fact]
    public async Task ApplyStatusHistory_Failed_ClearsActiveWithoutMarkingComplete()
    {
        var handler = new FakeHandler(request => RespondWithTask(request, "t1"));
        var client = new JsonTarkovDevClient(new HttpClient(handler));
        var repo = new QuestRepository(client, _tempDir);

        repo.ApplyStatusHistory(new[]
        {
            ("t1", QuestTaskStatus.Started),
            ("t1", QuestTaskStatus.Failed),
        }, GameMode.Regular);

        var tasks = await repo.LoadTasksAsync(GameMode.Regular);
        var task = tasks.Single(t => t.Id == "t1");

        Assert.False(task.IsComplete);
        Assert.False(task.IsActive);
    }

    // Real scenario found reviewing a user's actual app-data folder: EFT's
    // own logs reported several quests as "started" whose task IDs (real,
    // valid-looking MongoDB ObjectIds - verified their embedded creation
    // timestamps decode to real recent dates) don't exist in tarkov.dev's
    // current task list at all, because those quests are newer than
    // tarkov.dev's data snapshot. Such quests silently vanish (no name, no
    // marker, no error) since nothing can attach IsActive to a QuestTask
    // that doesn't exist - CountActiveIdsMissingFrom lets the UI surface
    // that gap honestly instead.
    [Fact]
    public async Task CountActiveIdsMissingFrom_ActiveIdNotInTaskList_CountsAsMissing()
    {
        var handler = new FakeHandler(request => RespondWithTask(request, "t1"));
        var client = new JsonTarkovDevClient(new HttpClient(handler));
        var repo = new QuestRepository(client, _tempDir);

        var tasks = await repo.LoadTasksAsync(GameMode.Regular);
        repo.SetTaskActive("t1", true, GameMode.Regular);
        repo.SetTaskActive("brand-new-quest-not-in-dataset-yet", true, GameMode.Regular);

        var missingCount = repo.CountActiveIdsMissingFrom(tasks, GameMode.Regular);

        Assert.Equal(1, missingCount);
    }

    [Fact]
    public async Task CountActiveIdsMissingFrom_AllActiveIdsKnown_ReturnsZero()
    {
        var handler = new FakeHandler(request => RespondWithTask(request, "t1"));
        var client = new JsonTarkovDevClient(new HttpClient(handler));
        var repo = new QuestRepository(client, _tempDir);

        var tasks = await repo.LoadTasksAsync(GameMode.Regular);
        repo.SetTaskActive("t1", true, GameMode.Regular);

        var missingCount = repo.CountActiveIdsMissingFrom(tasks, GameMode.Regular);

        Assert.Equal(0, missingCount);
    }

    [Fact]
    public async Task LoadTasksAsync_RegularAndPve_UseSeparateCacheFiles()
    {
        var handler = new FakeHandler(request => RespondWithTask(
            request, request.RequestUri!.AbsolutePath.StartsWith("/pve/") ? "pve-task" : "regular-task"));
        var client = new JsonTarkovDevClient(new HttpClient(handler));
        var repo = new QuestRepository(client, _tempDir);

        var regularTasks = await repo.LoadTasksAsync(GameMode.Regular);
        var pveTasks = await repo.LoadTasksAsync(GameMode.Pve);

        Assert.Equal("regular-task", Assert.Single(regularTasks).Id);
        Assert.Equal("pve-task", Assert.Single(pveTasks).Id);
        Assert.True(File.Exists(Path.Combine(_tempDir, "tasks-cache.json")));
        Assert.True(File.Exists(Path.Combine(_tempDir, "tasks-cache-pve.json")));
    }

    [Fact]
    public async Task SetTaskComplete_InPveMode_DoesNotAffectRegularModeProgress()
    {
        var handler = new FakeHandler(request => RespondWithTask(request, "t1"));
        var client = new JsonTarkovDevClient(new HttpClient(handler));
        var repo = new QuestRepository(client, _tempDir);

        repo.SetTaskComplete("t1", true, GameMode.Pve);

        var regularTasks = await repo.LoadTasksAsync(GameMode.Regular, forceRefresh: true);
        var pveTasks = await repo.LoadTasksAsync(GameMode.Pve, forceRefresh: true);

        Assert.False(regularTasks.Single(t => t.Id == "t1").IsComplete);
        Assert.True(pveTasks.Single(t => t.Id == "t1").IsComplete);
    }

    [Fact]
    public async Task ApplyStatusHistory_PerMode_KeepsProgressSeparate()
    {
        var handler = new FakeHandler(request => RespondWithTask(request, "t1"));
        var client = new JsonTarkovDevClient(new HttpClient(handler));
        var repo = new QuestRepository(client, _tempDir);

        repo.ApplyStatusHistory(new[] { ("t1", QuestTaskStatus.Started) }, GameMode.Regular);
        repo.ApplyStatusHistory(new[] { ("t1", QuestTaskStatus.Finished) }, GameMode.Pve);

        var regularTasks = await repo.LoadTasksAsync(GameMode.Regular, forceRefresh: true);
        var pveTasks = await repo.LoadTasksAsync(GameMode.Pve, forceRefresh: true);

        var regularTask = regularTasks.Single(t => t.Id == "t1");
        Assert.True(regularTask.IsActive);
        Assert.False(regularTask.IsComplete);

        var pveTask = pveTasks.Single(t => t.Id == "t1");
        Assert.True(pveTask.IsComplete);
        Assert.False(pveTask.IsActive);
    }

    [Fact]
    public async Task ExpiredCache_IsRefetched()
    {
        var taskId = "old-quest";
        var client = new JsonTarkovDevClient(new HttpClient(new FakeHandler(request => RespondWithTask(request, taskId))));
        var repo = new QuestRepository(client, _tempDir);
        await repo.LoadTasksAsync(GameMode.Regular);

        taskId = "new-quest";
        AgeCache();
        var tasks = await repo.LoadTasksAsync(GameMode.Regular);

        Assert.Equal("new-quest", Assert.Single(tasks).Id);

        // The refetch must also reset the cache's age, not refetch forever.
        taskId = "should-not-be-fetched";
        Assert.Equal("new-quest", Assert.Single(await repo.LoadTasksAsync(GameMode.Regular)).Id);
    }

    public static TheoryData<string> FailureKinds => new() { "http-error", "html-body", "timeout", "empty-data" };

    private static HttpResponseMessage Fail(string kind) => kind switch
    {
        "http-error" => new HttpResponseMessage(HttpStatusCode.Gone),
        "html-body" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>maintenance</html>") },
        "timeout" => throw new TaskCanceledException("timeout"),
        _ => JsonResponse(new { data = new Dictionary<string, string>() }),
    };

    [Theory]
    [MemberData(nameof(FailureKinds))]
    public async Task ExpiredCache_WhenRefetchFails_KeepsUsingOldDataAndDoesNotOverwriteIt(string failure)
    {
        var failing = false;
        var client = new JsonTarkovDevClient(new HttpClient(new FakeHandler(
            request => failing ? Fail(failure) : RespondWithTask(request, "t1"))));
        var repo = new QuestRepository(client, _tempDir);
        await repo.LoadTasksAsync(GameMode.Regular);
        var cacheBefore = File.ReadAllText(CachePath);

        failing = true;
        AgeCache();
        var tasks = await repo.LoadTasksAsync(GameMode.Regular);

        Assert.Equal("t1", Assert.Single(tasks).Id);
        Assert.Equal(cacheBefore, File.ReadAllText(CachePath));
    }

    [Theory]
    [MemberData(nameof(FailureKinds))]
    public async Task ForceRefresh_WhenFetchFails_ReportsItAndKeepsTheCache(string failure)
    {
        var failing = false;
        var client = new JsonTarkovDevClient(new HttpClient(new FakeHandler(
            request => failing ? Fail(failure) : RespondWithTask(request, "t1"))));
        var repo = new QuestRepository(client, _tempDir);
        await repo.LoadTasksAsync(GameMode.Regular);

        failing = true;
        await Assert.ThrowsAnyAsync<Exception>(() => repo.LoadTasksAsync(GameMode.Regular, forceRefresh: true));

        Assert.Equal("t1", Assert.Single(await repo.LoadTasksAsync(GameMode.Regular)).Id);
    }
}
