using easyTodo.App.ViewModels;
using easyTodo.Sync.Contracts;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

public sealed class SyncStatusTextTests
{
    private static readonly DateTime LocalStamp = new(2026, 12, 3, 14, 5, 0);
    private static readonly DateTimeOffset SyncAt = new(LocalStamp, TimeZoneInfo.Local.GetUtcOffset(LocalStamp));

    [Theory]
    [InlineData(SyncPhase.Online)]
    [InlineData(SyncPhase.Hosting)]
    public void Shows_last_sync_time_after_a_successful_sync(SyncPhase phase)
    {
        SyncStatusText.Format(phase, SyncAt).ShouldBe("上次同步 14:05");
    }

    [Fact]
    public void Shows_waiting_when_host_has_not_synced_yet()
    {
        SyncStatusText.Format(SyncPhase.Hosting, null).ShouldBe("等待同步");
    }

    [Fact]
    public void Shows_connected_when_online_without_a_recorded_sync()
    {
        SyncStatusText.Format(SyncPhase.Online, null).ShouldBe("已连接");
    }

    [Fact]
    public void Offline_keeps_the_last_sync_time_as_a_suffix()
    {
        SyncStatusText.Format(SyncPhase.Offline, null).ShouldBe("已离线");
        SyncStatusText.Format(SyncPhase.Offline, SyncAt).ShouldBe("已离线（上次 14:05）");
    }

    [Theory]
    [InlineData(SyncPhase.WaitingPairing, "等待配对")]
    [InlineData(SyncPhase.Connecting, "正在连接…")]
    [InlineData(SyncPhase.Syncing, "同步中…")]
    [InlineData(SyncPhase.PairRequired, "需要重新配对")]
    [InlineData(SyncPhase.Revoked, "设备已撤销")]
    [InlineData(SyncPhase.Incompatible, "协议不兼容")]
    public void Maps_each_phase_to_its_label(SyncPhase phase, string expected)
    {
        SyncStatusText.Format(phase, null).ShouldBe(expected);
    }
}