using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using easyTodo.Core.Models;
using easyTodo.Core.Storage;
using easyTodo.Sync.Contracts;
using easyTodo.Sync.Discovery;
using easyTodo.Sync.Protocol;
using easyTodo.Sync.Server;
using Shouldly;
using Xunit;
using TaskStatus = easyTodo.Core.Models.TaskStatus;

namespace easyTodo.Sync.Tests;

/// <summary>
/// 同步主机集成测试（开发文档 §12.2）：进程内 Kestrel + 临时数据目录，覆盖配对、鉴权、双向收敛与重启。
/// </summary>
public class SyncServerIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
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

    private sealed class FileTaskStore(string path) : ISyncTaskStore
    {
        private readonly JsonFileStore _store = new(path);

        public IReadOnlyList<TodoTask> LoadAll() => _store.LoadAll();

        public Task<IReadOnlyList<TodoTask>> LoadAllAsync(CancellationToken cancellationToken = default) =>
            _store.LoadAllAsync(cancellationToken);

        public Task SaveAsync(IReadOnlyList<TodoTask> tasks, CancellationToken cancellationToken = default) =>
            _store.SaveAsync(tasks, cancellationToken);
    }

    private sealed class RunningServer : IAsyncDisposable
    {
        public required SyncServerHostedService Service;
        public required string BaseUrl;
        public required string DataDir;

        public async ValueTask DisposeAsync() => await Service.StopAsync(CancellationToken.None);
    }

    private static async Task<RunningServer> StartServerAsync()
    {
        var dataDir = Path.Combine(Path.GetTempPath(), "easyTodo-sync-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dataDir);
        var options = new SyncOptions
        {
            Role = "host",
            Port = Random.Shared.Next(20000, 60000),
            DeviceId = Guid.NewGuid().ToString("N"),
            DeviceName = "test-host",
            DataDirectory = dataDir,
            TaskStore = new FileTaskStore(Path.Combine(dataDir, "tasks.json")),
        };

        var service = new SyncServerHostedService(options);
        await service.StartAsync(CancellationToken.None);
        var baseUrl = $"http://127.0.0.1:{options.Port}";
        using var probe = SyncHttp.Create(TimeSpan.FromMilliseconds(500));
        var ready = false;
        for (var i = 0; i < 50 && !ready; i++)
        {
            try
            {
                (await probe.GetAsync(baseUrl + SyncRoutes.Health)).EnsureSuccessStatusCode();
                ready = true;
            }
            catch
            {
                await Task.Delay(100);
            }
        }
        ready.ShouldBeTrue($"服务器未就绪（端口 {options.Port}）");
        return new RunningServer { Service = service, BaseUrl = baseUrl, DataDir = dataDir };
    }

    private static HttpClient ClientFor(RunningServer server, string? token = null)
    {
        var http = SyncHttp.Create(TimeSpan.FromSeconds(5));
        http.BaseAddress = new Uri(server.BaseUrl);
        if (token is not null)
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return http;
    }

    private static async Task<(string Token, string StoreId)> PairAsync(
        RunningServer server, string deviceId, string deviceName = "test-device")
    {
        using var http = ClientFor(server);
        var challengeResponse = await http.PostAsJsonAsync(SyncRoutes.PairChallenge,
            new PairChallengeRequest(deviceId, deviceName), JsonOptions);
        challengeResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var challenge = (await challengeResponse.Content.ReadFromJsonAsync<PairChallengeResponse>(JsonOptions))!;
        var clientNonce = PairingProof.NewNonce();
        var proof = PairingProof.Compute(
            server.Service.PairingCode, challenge.ChallengeId, challenge.ServerNonce, deviceId, clientNonce);
        var confirm = await http.PostAsJsonAsync(SyncRoutes.PairConfirm,
            new PairConfirmRequest(challenge.ChallengeId, deviceId, deviceName, clientNonce, proof), JsonOptions);
        confirm.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = (await confirm.Content.ReadFromJsonAsync<PairConfirmResponse>(JsonOptions))!;
        return (result.Token, result.StoreId);
    }

    private static async Task<SyncResponse> SyncAsync(HttpClient http, string deviceId, string storeId, long cursor,
        IReadOnlyList<TodoTask> changes, bool fullSync = false)
    {
        var response = await http.PostAsJsonAsync(SyncRoutes.Sync,
            new SyncRequest(deviceId, storeId, cursor, fullSync, false, changes), JsonOptions);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<SyncResponse>(JsonOptions))!;
    }

    [Fact]
    public async Task Two_clients_converge_via_bidirectional_sync()
    {
        await using var server = await StartServerAsync();
        var deviceA = Guid.NewGuid().ToString("N");
        var deviceB = Guid.NewGuid().ToString("N");
        var (tokenA, storeId) = await PairAsync(server, deviceA);
        var (tokenB, _) = await PairAsync(server, deviceB);
        var t0 = DateTimeOffset.Now;

        using var httpA = ClientFor(server, tokenA);
        using var httpB = ClientFor(server, tokenB);

        var taskX = MakeTask("A的任务", t0, deviceA);
        var a1 = await SyncAsync(httpA, deviceA, storeId, 0, [taskX]);
        a1.Applied.Count.ShouldBe(1);
        a1.Cursor.ShouldBeGreaterThan(0);

        var taskY = MakeTask("B的任务", t0.AddSeconds(1), deviceB);
        var b1 = await SyncAsync(httpB, deviceB, storeId, 0, [taskY], fullSync: true);
        b1.Changes.ShouldContain(t => t.Id == taskX.Id);

        var taskX2 = taskX with { Title = "A的任务-改", UpdatedAt = t0.AddSeconds(2) };
        var a2 = await SyncAsync(httpA, deviceA, storeId, a1.Cursor, [taskX2]);
        a2.Changes.ShouldContain(t => t.Id == taskY.Id);

        var b2 = await SyncAsync(httpB, deviceB, storeId, b1.Cursor, []);
        b2.Changes.ShouldContain(t => t.Id == taskX.Id && t.Title == "A的任务-改");
    }

    [Fact]
    public async Task Older_incoming_change_is_rejected()
    {
        await using var server = await StartServerAsync();
        var deviceId = Guid.NewGuid().ToString("N");
        var (token, storeId) = await PairAsync(server, deviceId);
        using var http = ClientFor(server, token);
        var t0 = DateTimeOffset.Now;

        var task = MakeTask("新版本", t0, deviceId);
        var r1 = await SyncAsync(http, deviceId, storeId, 0, [task]);
        r1.Applied.Count.ShouldBe(1);

        var older = task with { Title = "旧版本", UpdatedAt = t0.AddSeconds(-5) };
        var r2 = await SyncAsync(http, deviceId, storeId, r1.Cursor, [older]);
        r2.Rejected.ShouldContain(x => x.Id == task.Id && x.Reason == "older");
    }

    [Fact]
    public async Task Pairing_issues_token_and_requires_bearer()
    {
        await using var server = await StartServerAsync();
        var deviceId = Guid.NewGuid().ToString("N");
        using var http = ClientFor(server);

        var anonymous = await http.PostAsJsonAsync(SyncRoutes.Sync,
            new SyncRequest(deviceId, "any", 0, false, false, []), JsonOptions);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        var wrongPin = await http.PostAsJsonAsync(SyncRoutes.PairChallenge,
            new PairChallengeRequest(deviceId, "test-device"), JsonOptions);
        wrongPin.StatusCode.ShouldBe(HttpStatusCode.OK);
        var challenge = (await wrongPin.Content.ReadFromJsonAsync<PairChallengeResponse>(JsonOptions))!;
        var nonce = PairingProof.NewNonce();
        var badProof = PairingProof.Compute(
            server.Service.PairingCode == "000000" ? "111111" : "000000",
            challenge.ChallengeId, challenge.ServerNonce, deviceId, nonce);
        var confirm = await http.PostAsJsonAsync(SyncRoutes.PairConfirm,
            new PairConfirmRequest(challenge.ChallengeId, deviceId, "test-device", nonce, badProof), JsonOptions);
        confirm.StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var (token, storeId) = await PairAsync(server, deviceId);
        using var authed = ClientFor(server, token);
        var sync = await SyncAsync(authed, deviceId, storeId, 0, [], fullSync: true);
        sync.StoreId.ShouldBe(storeId);
    }

    [Fact]
    public async Task Health_reports_store_and_revision()
    {
        await using var server = await StartServerAsync();
        using var http = ClientFor(server);
        var health = await http.GetFromJsonAsync<HealthResponse>(SyncRoutes.Health, JsonOptions);
        health!.ProtocolVersion.ShouldBe(SyncProtocol.Version);
        health.StoreId.ShouldBe(server.Service.StoreId);
        health.Revision.ShouldBeGreaterThanOrEqualTo(0);
    }

    /// <summary>协议字段名必须是 camelCase（手机端严格解析）；配对挑战是首包，字段错名会报「主机未返回有效配对挑战」。</summary>
    [Fact]
    public async Task Protocol_json_uses_camel_case_field_names()
    {
        await using var server = await StartServerAsync();
        using var http = ClientFor(server);

        using var health = JsonDocument.Parse(await http.GetStringAsync(SyncRoutes.Health));
        health.RootElement.TryGetProperty("protocolVersion", out _).ShouldBeTrue();
        health.RootElement.TryGetProperty("deviceId", out _).ShouldBeTrue();
        health.RootElement.TryGetProperty("deviceName", out _).ShouldBeTrue();
        health.RootElement.TryGetProperty("storeId", out _).ShouldBeTrue();
        health.RootElement.TryGetProperty("revision", out _).ShouldBeTrue();

        var deviceId = Guid.NewGuid().ToString("N");
        var response = await http.PostAsJsonAsync(SyncRoutes.PairChallenge,
            new PairChallengeRequest(deviceId, "phone"), JsonOptions);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var challenge = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        challenge.RootElement.TryGetProperty("challengeId", out _).ShouldBeTrue();
        challenge.RootElement.TryGetProperty("serverNonce", out _).ShouldBeTrue();
        challenge.RootElement.TryGetProperty("expiresAt", out _).ShouldBeTrue();
        challenge.RootElement.TryGetProperty("hostDeviceId", out _).ShouldBeTrue();
        challenge.RootElement.TryGetProperty("protocolVersion", out _).ShouldBeTrue();
    }
}