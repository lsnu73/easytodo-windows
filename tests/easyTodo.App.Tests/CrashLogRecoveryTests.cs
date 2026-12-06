using easyTodo.App.Services;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

public sealed class CrashLogRecoveryTests
{
    [Fact]
    public void Crash_query_uses_utc_window_and_both_crash_providers()
    {
        var since = new DateTimeOffset(2026, 12, 6, 15, 45, 0, TimeSpan.FromHours(8));

        var query = CrashLogRecovery.BuildCrashQuery(since);

        query.ShouldContain("2026-12-06T07:44:00.000Z"); // 提前 1 分钟，避免时钟/写入误差
        query.ShouldContain(".NET Runtime");
        query.ShouldContain("Application Error");
        query.ShouldContain("TimeCreated[@SystemTime >=");
    }

    [Fact]
    public void Marker_timestamp_round_trips()
    {
        var fallback = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

        var parsed = CrashLogRecovery.ParseMarker("2026-12-06T07:45:00.0000000+00:00", fallback);

        parsed.ShouldBe(new DateTimeOffset(2026, 12, 6, 7, 45, 0, TimeSpan.Zero));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-date")]
    public void Bad_marker_content_falls_back_to_file_time(string text)
    {
        var fallback = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

        CrashLogRecovery.ParseMarker(text, fallback).ShouldBe(fallback);
    }
}