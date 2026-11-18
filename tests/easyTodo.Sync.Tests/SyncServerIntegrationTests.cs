using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Models;
using TaskStatus = easyTodo.Core.Models.TaskStatus;
using easyTodo.Core.Storage;
using easyTodo.Core.Sync;
using easyTodo.SyncServer;
using Shouldly;
using Xunit;

namespace easyTodo.Sync.Tests;

/// <summary>
/// 同步两进程收敛集成测试（开发文档 12.3/12.5；进程内启动 Kestrel，模拟 A/B 两客户端双向同步）。
/// 数据目录隔离到临时文件夹，不污染真实 %APPDATA%。
/// </summary>
public class SyncServerIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static TodoTask MakeTask(string title, DateTimeOffset updated, string device) => new()
    {
        Id = Guid.NewGuid(),
        Title = title,
        UpdatedAt = updated,
        DeviceId = device,
        Status = TaskStatus.Active,
    };

    private sealed class RunningServer : IAsyncDisposable
    {
        public required SyncServerHostedService Service;
        public required string BaseUrl;
        public required string DataDir;
        public required ITodoStore Store;

        public async ValueTask DisposeAsync()
        {
            await Service.StopAsync(CancellationToken.None);
        }
    }

    private static async Task<RunningServer> StartServerAsync()
    {
        var dataDir = Path.Combine(Path.GetTempPath(), "easyTodo-sync-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dataDir);
        var store = new JsonFileStore(Path.Combine(dataDir, "tasks.json"));
        var options = new SyncOptions
        {
            Role = "host",
            Port = 0, // Kestrel 不支持 0 动态端口时的 UseUrls 固定端口方案 → 用随机高位端口
            DeviceId = "test-host",
            DataDirectory = dataDir,
        };
        options.Port = Random.Shared.Next(20000, 60000);

        var service = new SyncServerHostedService(options, store);
        await service.StartAsync(CancellationToken.None);
        // 轮询 /health 就绪（Kestrel 绑定异步，固定等待有竞态）
        var baseUrl = $"http://127.0.0.1:{options.Port}";
        using var probe = new HttpClient { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromMilliseconds(500) };
        var ready = false;
        for (var i = 0; i < 50 && !ready; i++)
        {
            try
            {
                (await probe.GetAsync(SyncRoutes.Health)).EnsureSuccessStatusCode();
                ready = true;
            }
            catch
            {
                await Task.Delay(100);
            }
        }
        ready.ShouldBeTrue($"服务器未就绪（端口 {options.Port}）");
        return new RunningServer { Service = service, BaseUrl = baseUrl, DataDir = dataDir, Store = store };
    }

    private static HttpClient ClientFor(RunningServer server, string? token = null)
    {
        var http = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
        if (token is not null)
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return http;
    }

    private static async Task<SyncResponse> SyncAsync(HttpClient http, string deviceId, long cursor,
        IReadOnlyList<TodoTask> changes, int? notifyPort = null)
    {
        var response = await http.PostAsJsonAsync(SyncRoutes.Sync, new SyncRequest(deviceId, cursor, changes, notifyPort), JsonOptions);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<SyncResponse>(JsonOptions))!;
    }

    [Fact]
    public async Task Two_clients_converge_via_bidirectional_sync()
    {
        await using var server = await StartServerAsync();
        var t0 = DateTimeOffset.Now;

        // A 上传任务 X
        var taskX = MakeTask("A的任务", t0, "device-A");
        var a1 = await SyncAsync(ClientFor(server), "device-A", 0, [taskX]);
        a1.Applied.Count.ShouldBe(1);
        a1.Cursor.ShouldBeGreaterThan(0);

        // B（cursor=0）上传任务 Y，拉回应含 X
        var taskY = MakeTask("B的任务", t0.AddSeconds(1), "device-B");
        var b1 = await SyncAsync(ClientFor(server), "device-B", 0, [taskY]);
        b1.Changes.ShouldContain(t => t.Id == taskX.Id);

        // A 再同步：拉回 Y；LWW 更新 X 的新版本也能到达 B
        var taskX2 = taskX with { Title = "A的任务-改", UpdatedAt = t0.AddSeconds(2) };
        var a2 = await SyncAsync(ClientFor(server), "device-A", a1.Cursor, [taskX2]);
        a2.Changes.ShouldContain(t => t.Id == taskY.Id);

        // B 增量拉取：cursor=b1.Cursor → 只见 X 的 rev2（revision ∈ (cursor, new]）
        var b2 = await SyncAsync(ClientFor(server), "device-B", b1.Cursor, []);
        b2.Changes.ShouldContain(t => t.Id == taskX.Id && t.Title == "A的任务-改");

        // 权威收敛：服务器上同时存在 X(v2) 与 Y
        var all = server.Store.LoadAll();
        all.Count(t => t.Id == taskX.Id).ShouldBe(1);
        all.Single(t => t.Id == taskX.Id).Title.ShouldBe("A的任务-改");
        all.ShouldContain(t => t.Id == taskY.Id);
    }

    [Fact]
    public async Task Older_incoming_change_is_rejected()
    {
        await using var server = await StartServerAsync();
        var t0 = DateTimeOffset.Now;

        var task = MakeTask("新版本", t0, "device-A");
        var r1 = await SyncAsync(ClientFor(server), "device-A", 0, [task]);
        r1.Applied.Count.ShouldBe(1);

        var older = task with { Title = "旧版本", UpdatedAt = t0.AddSeconds(-5) };
        var r2 = await SyncAsync(ClientFor(server), "device-B", r1.Cursor, [older]);
        r2.Rejected.ShouldContain(x => x.Id == task.Id && x.Reason == "older");

        server.Store.LoadAll().Single(t => t.Id == task.Id).Title.ShouldBe("新版本");
    }

    [Fact]
    public async Task Server_revision_survives_restart()
    {
        await using var server = await StartServerAsync();
        var task = MakeTask("任务", DateTimeOffset.Now, "device-A");
        var r1 = await SyncAsync(ClientFor(server), "device-A", 0, [task]);
        var revisionAfterSync = r1.Cursor;
        revisionAfterSync.ShouldBeGreaterThan(0);

        await server.DisposeAsync();

        // 重启：同 DataDirectory，revision 不得回退（否则客户端 cursor > revision 漏拉）
        var restarted = new SyncServerHostedService(
            new SyncOptions
            {
                Role = "host",
                Port = Random.Shared.Next(20000, 60000),
                DeviceId = "test-host",
                DataDirectory = server.DataDir,
            },
            server.Store);
        await restarted.StartAsync(CancellationToken.None);
        await Task.Delay(600);
        restarted.Revision.ShouldBe(revisionAfterSync);
        await restarted.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Pairing_issues_token_and_requires_bearer()
    {
        await using var server = await StartServerAsync();
        var http = ClientFor(server);

        // 未配对 → 不鉴权（骨架兼容）
        (await http.GetAsync(SyncRoutes.Health)).StatusCode.ShouldBe(HttpStatusCode.OK);

        // 错误配对码 → 403
        var badPair = await http.PostAsJsonAsync(SyncRoutes.Pair, new PairRequest("device-A", "000000"), JsonOptions);
        badPair.StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // 正确配对码 → token
        var pair = await http.PostAsJsonAsync(SyncRoutes.Pair, new PairRequest("device-A", server.Service.PairingCode), JsonOptions);
        pair.StatusCode.ShouldBe(HttpStatusCode.OK);
        var token = (await pair.Content.ReadFromJsonAsync<PairResponse>(JsonOptions))!.Token;
        token.ShouldNotBeEmpty();

        // 配对后：无 Bearer → 401；带 Bearer → 正常同步
        var noAuth = await http.PostAsJsonAsync(SyncRoutes.Sync, new SyncRequest("device-A", 0, []), JsonOptions);
        noAuth.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        using var authed = ClientFor(server, token);
        var sync = await SyncAsync(authed, "device-A", 0, []); // 空库空批次 → cursor 可为 0，只验证鉴权通过
        sync.Cursor.ShouldBeGreaterThanOrEqualTo(0);
    }

    [Fact]
    public async Task Health_reports_revision()
    {
        await using var server = await StartServerAsync();
        var health = await ClientFor(server).GetFromJsonAsync<HealthResponse>(SyncRoutes.Health, JsonOptions);
        health!.Revision.ShouldBeGreaterThanOrEqualTo(0);
    }
}
