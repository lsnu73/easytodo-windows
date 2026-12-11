using System.Text.Json.Serialization;
using easyTodo.Core.Models;

namespace easyTodo.Sync.Contracts;

/// <summary>同步协议常量（开发文档 §7.1）。</summary>
public static class SyncProtocol
{
    public const int Version = 3;
    public const int DefaultHttpPort = 58080;
    public const int DefaultDiscoveryPort = 58082;
    public const string Magic = "EASYTODO";
    public const int MaxChangesPerRequest = 1000;
    public const int ChallengeLifetimeSeconds = 60;
    public const int PairingFailureLimit = 5;
    public const int PairingCooldownMinutes = 15;
    public const int PairingGlobalAttemptsPerMinute = 30;

    /// <summary>本地变更合并窗口：客户端上传与主机本地广播都等待该时长，连续编辑合并为一次同步。</summary>
    public const int LocalChangeDebounceSeconds = 30;
}

public static class SyncRoutes
{
    public const string Health = "/api/v1/health";
    public const string PairChallenge = "/api/v1/pair/challenge";
    public const string PairConfirm = "/api/v1/pair/confirm";
    public const string Events = "/api/v1/events";
    public const string Sync = "/api/v1/sync";
    public const string Heartbeat = "/api/v1/heartbeat";
    public const string Disconnect = "/api/v1/disconnect";
}

/// <summary>同步运行时配置（settings.json 与存储路径由 App 适配器注入）。</summary>
public sealed class SyncOptions
{
    /// <summary>host = 启动 Kestrel 与发现应答；client = 发现/配对/SSE/对账。</summary>
    public string Role { get; set; } = "client";

    /// <summary>当前主机地址（客户端用，如 http://192.168.1.10:58080）。</summary>
    public string? HostUrl { get; set; }

    public int Port { get; set; } = SyncProtocol.DefaultHttpPort;

    public int DiscoveryPort { get; set; } = SyncProtocol.DefaultDiscoveryPort;

    /// <summary>本安装实例的稳定设备 ID（GUID），LWW 平局拆分与设备绑定都使用它。</summary>
    public string DeviceId { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>设备展示名（电脑名），不参与身份裁决。</summary>
    public string DeviceName { get; set; } = Environment.MachineName;

    /// <summary>客户端当前主机的数据空间 ID；换主机后重置游标。</summary>
    public string? StoreId { get; set; }

    /// <summary>客户端长期 Bearer Token（本机凭据，不参与同步）。</summary>
    public string? Token { get; set; }

    /// <summary>手动断开后阻止自动重连，直到用户再次连接。</summary>
    public bool ManualDisconnect { get; set; }

    public string? DataDirectory { get; set; }

    /// <summary>任务存储适配器（App 的 ITodoStore 适配或未来云端实现）。</summary>
    public ISyncTaskStore? TaskStore { get; set; }

    /// <summary>真实同步状态回调（UI 层只消费，不参与协议）。</summary>
    public Action<SyncStatus>? StatusChanged { get; set; }

    /// <summary>主机 Kestrel 绑定端口失败（端口被占用或无权限）时回调；UI 层据此发布系统错误通知。</summary>
    public Action<Exception>? ServerStartFailed { get; set; }

    private string StateDir => DataDirectory
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "easyTodo", "data");

    public string ServerStatePath => Path.Combine(StateDir, "sync-server-state.json");
    public string DevicesPath => Path.Combine(StateDir, "sync-devices.json");
    public string ClientStatePath => Path.Combine(StateDir, "sync-state.json");
    public string LegacyTokensPath => Path.Combine(StateDir, "sync-tokens.json");
}

/// <summary>任务存储端口：读取权威任务、整批原子保存。</summary>
public interface ISyncTaskStore
{
    IReadOnlyList<TodoTask> LoadAll();
    Task<IReadOnlyList<TodoTask>> LoadAllAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(IReadOnlyList<TodoTask> tasks, CancellationToken cancellationToken = default);
}

/// <summary>一条等待主机确认的本地任务操作；任务载荷是完整状态，删除通过墓碑表达。</summary>
public sealed record SyncOperation(Guid OperationId, TodoTask Task, DateTimeOffset EnqueuedAt);

/// <summary>
/// 事务型同步存储（桌面真实实现）：本地写与待发操作分开记录，远端应用与本地写共用同一把锁。
/// 同步模块只通过本接口读写发件箱；未实现该接口的测试存储走旧路径。
/// </summary>
public interface ISyncOperationStore : ISyncTaskStore
{
    Task<IReadOnlyList<SyncOperation>> LoadPendingOperationsAsync(CancellationToken cancellationToken = default);

    Task AcknowledgeOperationsAsync(IReadOnlyList<Guid> operationIds, CancellationToken cancellationToken = default);

    Task DiscardPendingOperationsAsync(CancellationToken cancellationToken = default);

    /// <summary>把当前全部本地任务登记为待发送操作（首次合并到新主机时使用）。</summary>
    Task EnqueueAllAsync(CancellationToken cancellationToken = default);

    /// <summary>在同一把写锁内读取当前任务、应用远端结果并保存；不走本地发件箱。</summary>
    Task<T> MutateTasksAsync<T>(
        Func<IReadOnlyList<TodoTask>, (IReadOnlyList<TodoTask> Tasks, T Result)> mutate,
        CancellationToken cancellationToken = default);

    /// <summary>用主机全量结果替换本地任务，同时保留尚未发送的本地操作。</summary>
    Task ReplaceTasksPreservingPendingAsync(IReadOnlyList<TodoTask> tasks,
        IReadOnlyCollection<Guid>? excludeOperationIds = null, CancellationToken cancellationToken = default);
}

public enum SyncPhase
{
    WaitingPairing,
    Hosting,
    Connecting,
    Syncing,
    Online,
    Offline,
    PairRequired,
    Revoked,
    Incompatible,
}

public sealed record SyncStatus(
    SyncPhase Phase,
    bool IsSyncing,
    DateTimeOffset? LastSyncedAt,
    string? HostName = null);

public sealed record RejectedItem(Guid Id, string Reason);

public sealed record PairedDeviceInfo(
    string DeviceId,
    string DeviceName,
    string? LastAddress,
    DateTimeOffset PairedAt,
    DateTimeOffset? LastSeenAt);

// ===== HTTP 契约（§7） =====

public sealed record HealthResponse(
    string Status,
    int ProtocolVersion,
    string DeviceId,
    string DeviceName,
    string StoreId,
    long Revision);

public sealed record PairChallengeRequest(string DeviceId, string DeviceName);

public sealed record PairChallengeResponse(
    string ChallengeId,
    string ServerNonce,
    DateTimeOffset ExpiresAt,
    string HostDeviceId,
    int ProtocolVersion);

public sealed record PairConfirmRequest(
    string ChallengeId,
    string DeviceId,
    string DeviceName,
    string ClientNonce,
    string Proof);

public sealed record PairConfirmResponse(string Token, string DeviceId, string StoreId, int ProtocolVersion);

public sealed record SyncRequest(
    string DeviceId,
    string StoreId,
    long Cursor,
    bool FullSync,
    bool MergeLocal,
    IReadOnlyList<TodoTask> Changes);

public sealed record SyncResponse(
    string StoreId,
    long Cursor,
    IReadOnlyList<string> Applied,
    IReadOnlyList<RejectedItem> Rejected,
    IReadOnlyList<TodoTask> Changes,
    bool ResetRequired);

public sealed record HeartbeatResponse(long Revision, string StoreId);

public sealed record SseEnvelope(long Revision, string StoreId);

// ===== 发现契约（§5.2）：UDP 报文字段按文档使用 snake_case =====

public sealed record UdpDiscoverRequest(
    [property: JsonPropertyName("magic")] string Magic,
    [property: JsonPropertyName("ver")] int Ver,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("client_nonce")] string ClientNonce);

public sealed record UdpOfferResponse(
    [property: JsonPropertyName("magic")] string Magic,
    [property: JsonPropertyName("ver")] int Ver,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("client_nonce")] string ClientNonce,
    [property: JsonPropertyName("device_id")] string DeviceId,
    [property: JsonPropertyName("store_id")] string StoreId,
    [property: JsonPropertyName("device_name")] string DeviceName,
    [property: JsonPropertyName("http_port")] int HttpPort);

/// <summary>已通过 /health 校验的可用主机。</summary>
public sealed record DiscoveredHost(
    string DeviceId,
    string StoreId,
    string DeviceName,
    string Address,
    int Port,
    DateTimeOffset LastSeen)
{
    public string Url => $"http://{Address}:{Port}";
}