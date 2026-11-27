using System.Text.Json;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Models;
using easyTodo.Core.Storage;
using Shouldly;
using Xunit;

namespace easyTodo.Core.Tests;

/// <summary>
/// JsonFileStore / LoadConvergence 收敛矩阵（开发文档 4.2 / 16 节：坏 JSON 矩阵 + schema 1→2 迁移）。
/// </summary>
public class JsonFileStoreTests : IDisposable
{
    private readonly string _dir;
    private readonly JsonFileStore _store;

    public JsonFileStoreTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "easytodo-tests-" + Guid.NewGuid().ToString("N"));
        _store = new JsonFileStore(Path.Combine(_dir, "tasks.json"));
    }

    public void Dispose() => TryDelete(_dir);

    private static void TryDelete(string path)
    {
        try { Directory.Delete(path, true); } catch (IOException) { }
    }

    private static TodoTask Task(string title, DateTimeOffset updated, string device = "A") => new()
    {
        Id = Guid.NewGuid(),
        Title = title,
        UpdatedAt = updated,
        DeviceId = device,
    };

    [Fact]
    public async Task Save_then_load_roundtrips_tasks()
    {
        var watering = Task("给绿萝浇水", DateTimeOffset.Parse("2026-11-18T08:30:00+08:00"));
        watering.DueAt = DateTimeOffset.Parse("2026-11-18T08:30:00+08:00");
        watering.Reminder = new ReminderRule(ReminderMode.Before5Minutes);
        watering.Recurrence = RecurrenceRule.Daily;
        var tasks = new List<TodoTask> { watering };

        await _store.SaveAsync(tasks);
        var loaded = await _store.LoadAllAsync();

        loaded.Count.ShouldBe(1);
        loaded[0].Title.ShouldBe("给绿萝浇水");
        loaded[0].Reminder!.Mode.ShouldBe(ReminderMode.Before5Minutes);
        loaded[0].Recurrence.ShouldBe(RecurrenceRule.Daily);
    }

    [Fact]
    public async Task Save_writes_schemaVersion_2_and_no_tmp_leftover()
    {
        await _store.SaveAsync([Task("x", DateTimeOffset.UtcNow)]);
        var json = await File.ReadAllTextAsync(Path.Combine(_dir, "tasks.json"));

        json.ShouldContain("\"schemaVersion\": 2");
        File.Exists(Path.Combine(_dir, "tasks.json.tmp")).ShouldBeFalse();
    }

    [Fact]
    public async Task Load_missing_file_returns_empty()
    {
        (await _store.LoadAllAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task Load_corrupt_file_backs_up_and_starts_empty()
    {
        await File.WriteAllTextAsync(Path.Combine(_dir, "tasks.json"), "{ not valid json !!!");

        var loaded = await _store.LoadAllAsync();

        loaded.ShouldBeEmpty();
        Directory.GetFiles(_dir, "tasks.json.corrupt-*").Length.ShouldBe(1);
    }

    [Fact]
    public async Task Load_root_not_object_backs_up_and_starts_empty()
    {
        await File.WriteAllTextAsync(Path.Combine(_dir, "tasks.json"), "[1,2,3]");

        var loaded = await _store.LoadAllAsync();

        loaded.ShouldBeEmpty();
        Directory.GetFiles(_dir, "tasks.json.corrupt-*").Length.ShouldBe(1);
    }

    [Fact]
    public async Task Load_skips_bad_entries_but_keeps_good_ones()
    {
        var good = JsonSerializer.Serialize(Task("好任务", DateTimeOffset.UtcNow), LoadConvergence.SerializerOptions);
        var json = $$"""
            { "schemaVersion": 2, "tasks": [ {{good}}, { "id": "bad" }, "junk" ] }
            """;
        await File.WriteAllTextAsync(Path.Combine(_dir, "tasks.json"), json);

        var loaded = await _store.LoadAllAsync();

        loaded.Count.ShouldBe(1);
        loaded[0].Title.ShouldBe("好任务");
    }

    [Fact]
    public async Task Load_schema_v1_migrates_reminder_at_to_ontime_and_start_at()
    {
        // 旧版数据：无 StartAt/Recurrence/Reminder 字段，只有 ReminderAt
        var json = """
            { "schemaVersion": 1, "tasks": [ {
                "id": "11111111-2222-3333-4444-555555555555",
                "title": "旧任务",
                "dueAt": "2026-01-01T09:00:00+08:00",
                "reminderAt": "2026-01-01T08:55:00+08:00",
                "status": "Active",
                "updatedAt": "2026-01-01T08:00:00+08:00",
                "deviceId": "A",
                "revision": 0
            } ] }
            """;
        await File.WriteAllTextAsync(Path.Combine(_dir, "tasks.json"), json);

        var loaded = await _store.LoadAllAsync();

        loaded.Count.ShouldBe(1);
        loaded[0].StartAt.ShouldBe(DateTimeOffset.Parse("2026-01-01T08:55:00+08:00"));
        loaded[0].Reminder!.Mode.ShouldBe(ReminderMode.OnTime);
    }

    [Fact]
    public async Task Save_failure_reports_stage_and_immutable_snapshot()
    {
        var path = Path.Combine(_dir, "tasks.json");
        var tmpPath = path + ".tmp";
        await _store.SaveAsync([Task("disk", DateTimeOffset.UtcNow)]);
        var before = await File.ReadAllTextAsync(path);
        Directory.CreateDirectory(tmpPath);
        var task = Task("memory", DateTimeOffset.UtcNow);
        task.PrerequisiteIds.Add(Guid.NewGuid());
        task.DeletedAt = DateTimeOffset.UtcNow;
        TaskSaveFailure? failure = null;
        _store.SaveFailed += (_, value) => failure = value;

        var error = await Record.ExceptionAsync(() => _store.SaveAsync([task]));

        error.ShouldNotBeNull();
        failure.ShouldNotBeNull();
        failure.Stage.ShouldBe(TaskSaveStage.WriteTemporaryFile);
        failure.TaskCount.ShouldBe(1);
        failure.FilePath.ShouldBe(path);
        (await File.ReadAllTextAsync(path)).ShouldBe(before);
        task.Title = "changed";
        task.PrerequisiteIds.Clear();
        using var snapshot = JsonDocument.Parse(failure.Json);
        var saved = snapshot.RootElement.GetProperty("tasks")[0];
        saved.GetProperty("Title").GetString().ShouldBe("memory");
        saved.GetProperty("PrerequisiteIds").GetArrayLength().ShouldBe(1);
        saved.GetProperty("DeletedAt").ValueKind.ShouldBe(JsonValueKind.String);
    }

    [Fact]
    public async Task Serialized_snapshot_roundtrips_all_tasks_including_tombstones()
    {
        var active = Task("active", DateTimeOffset.UtcNow);
        active.PrerequisiteIds.Add(Guid.NewGuid());
        var deleted = Task("deleted", DateTimeOffset.UtcNow);
        deleted.DeletedAt = DateTimeOffset.UtcNow;
        var json = LoadConvergence.SerializeFile([active, deleted]);
        var path = Path.Combine(_dir, "export.json");
        await File.WriteAllTextAsync(path, json);

        var loaded = await new JsonFileStore(path).LoadAllAsync();

        loaded.Count.ShouldBe(2);
        loaded[0].PrerequisiteIds.Count.ShouldBe(1);
        loaded[1].DeletedAt.ShouldNotBeNull();
    }

    [Fact]
    public async Task Load_schema_v1_without_reminder_at_stays_without_reminder()
    {
        var json = """
            { "schemaVersion": 1, "tasks": [ {
                "id": "11111111-2222-3333-4444-555555555556",
                "title": "无提醒旧任务",
                "status": "Active",
                "updatedAt": "2026-01-01T08:00:00+08:00",
                "deviceId": "A"
            } ] }
            """;
        await File.WriteAllTextAsync(Path.Combine(_dir, "tasks.json"), json);

        var loaded = await _store.LoadAllAsync();

        loaded.Count.ShouldBe(1);
        loaded[0].Reminder.ShouldBeNull();
        loaded[0].StartAt.ShouldBeNull();
    }
}
