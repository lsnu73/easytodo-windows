using easyTodo.Sync.Contracts;

namespace easyTodo.App.ViewModels;

/// <summary>标题栏同步芯片文案：只由同步阶段与最近成功同步时间决定。</summary>
public static class SyncStatusText
{
    public static string Format(SyncPhase phase, DateTimeOffset? lastSyncedAt) => phase switch
    {
        SyncPhase.WaitingPairing => "等待配对",
        SyncPhase.Hosting => LastSynced(lastSyncedAt) ?? "等待同步",
        SyncPhase.Connecting => "正在连接…",
        SyncPhase.Syncing => "同步中…",
        SyncPhase.Online => LastSynced(lastSyncedAt) ?? "已连接",
        SyncPhase.Offline => lastSyncedAt is { } last
            ? $"已离线（上次 {last.ToLocalTime():HH:mm}）"
            : "已离线",
        SyncPhase.PairRequired => "需要重新配对",
        SyncPhase.Revoked => "设备已撤销",
        SyncPhase.Incompatible => "协议不兼容",
        _ => "等待同步",
    };

    private static string? LastSynced(DateTimeOffset? lastSyncedAt) =>
        lastSyncedAt is { } last ? $"上次同步 {last.ToLocalTime():HH:mm}" : null;
}