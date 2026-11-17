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

    /// <summary>
    /// 客户端侧存储工厂（客户端引擎取本地任务用；App 注入，Client 类库不直接依赖具体存储实现）。
    /// </summary>
    public Func<Abstractions.ITodoStore>? StoreFactory { get; set; }
}

// ===== 协议契约（开发文档 12.3） =====

/// <summary>POST /api/v1/sync 请求。</summary>
public sealed record SyncRequest(string DeviceId, long Cursor, IReadOnlyList<TodoTask> Changes);

/// <summary>POST /api/v1/sync 响应。</summary>
public sealed record SyncResponse(
    long Cursor,
    IReadOnlyList<string> Applied,
    IReadOnlyList<RejectedItem> Rejected,
    IReadOnlyList<TodoTask> Changes);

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
}
