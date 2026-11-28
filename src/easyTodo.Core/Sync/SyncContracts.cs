using easyTodo.Core.Models;

namespace easyTodo.Core.Sync;

/// <summary>同步运行时配置（开发文档 12.1：角色为运行时配置，同一安装包）。</summary>
public sealed class SyncOptions
{
    /// <summary>host = 启动 Kestrel 承载同步 API；client = 心跳/对账。</summary>
    public string Role { get; set; } = "client";

    /// <summary>主机地址（client 用；如 http://192.168.1.10:58080）。</summary>
    public string? HostUrl { get; set; }

    /// <summary>监听端口（host 用）。</summary>
    public int Port { get; set; } = 58080;

    /// <summary>本机设备 ID（LWW 平局拆分）。</summary>
    public string DeviceId { get; set; } = Environment.MachineName;

    /// <summary>Bearer 配对令牌（12.2 配对签发；骨架期可空 = 不鉴权 ?）。</summary>
    public string? Token { get; set; }

    /// <summary>客户端同步状态回调（是否开始、最近成功时间、成功/失败）；UI 层只消费，不参与协议。</summary>
    public Action<SyncStatus>? StatusChanged { get; set; }

    /// <summary>
    /// 客户端侧存储工厂（客户端引擎取本地任务用；App 注入，Client 类库不直接依赖具体存储实现）。
    /// </summary>
    public Func<Abstractions.ITodoStore>? StoreFactory { get; set; }

    /// <summary>同步状态文件目录（server revision/tokens、client cursor/snapshot）；null = 默认 %APPDATA%/easyTodo/data。测试注入临时目录。</summary>
    public string? DataDirectory { get; set; }

    private string StateDir => DataDirectory
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "easyTodo", "data");

    /// <summary>主机 revision/token 状态文件路径。</summary>
    public string ServerStatePath => Path.Combine(StateDir, "sync-server-state.json");
    public string TokensPath => Path.Combine(StateDir, "sync-tokens.json");

    /// <summary>客户端游标/快照状态文件路径。</summary>
    public string ClientStatePath => Path.Combine(StateDir, "sync-state.json");
}

// ===== 协议契约（开发文档 12.3） =====

/// <summary>POST /api/v1/sync 请求。</summary>
/// <param name="ClientNotifyPort">客户端本地 notify 监听端口（null = 不接收推送，靠心跳收敛）。</param>
public sealed record SyncRequest(string DeviceId, long Cursor, IReadOnlyList<TodoTask> Changes, int? ClientNotifyPort = null);

/// <summary>POST /api/v1/pair 请求/响应：配对码换长期 token（12.2-3）。</summary>
public sealed record PairRequest(string DeviceId, string Code);
public sealed record PairResponse(string Token);

/// <summary>POST /api/v1/sync 响应。</summary>
public sealed record SyncResponse(
    long Cursor,
    IReadOnlyList<string> Applied,
    IReadOnlyList<RejectedItem> Rejected,
    IReadOnlyList<TodoTask> Changes);

public sealed record SyncStatus(bool IsSyncing, DateTimeOffset? LastSyncedAt, bool? Succeeded);

/// <summary>被拒绝的变更（older = 本地已有更新版本）。</summary>
public sealed record RejectedItem(Guid Id, string Reason);

/// <summary>GET /api/v1/health 响应。</summary>
public sealed record HealthResponse(long Revision, string DeviceId);

/// <summary>POST /api/v1/notify（主机→客户端，仅通知 revision 前进，不含数据）。</summary>
public sealed record NotifyRequest(long Revision);

public static class SyncRoutes
{
    public const string Health = "/api/v1/health";
    public const string Sync = "/api/v1/sync";
    public const string Notify = "/api/v1/notify";
    public const string Pair = "/api/v1/pair";
}
