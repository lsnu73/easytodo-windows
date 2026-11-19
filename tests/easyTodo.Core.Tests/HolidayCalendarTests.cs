using System.Net;
using System.Net.Http;
using System.Text;
using easyTodo.Core.Scheduling;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using Xunit;

namespace easyTodo.Core.Tests;

/// <summary>
/// HolidayCalendar：API 拉取映射 / 落盘缓存+有效期判断（今天 &lt;= LastHoliday 到期重新拉取）/
/// 手动刷新一天额度 / 失败降级 / 角标判定（任务6，INV-002 收敛式）。时间一律注入 FakeTimeProvider。
/// </summary>
public class HolidayCalendarTests : IDisposable
{
    private sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
        : HttpMessageHandler
    {
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            return await respond(request, ct);
        }
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json"),
    };

    private const string ApiJson = """
        {
          "code": 0,
          "msg": "success",
          "data": [
            { "date": "2028-01-01", "name": "元旦", "type": "holiday" },
            { "date": "2028-01-02", "name": "元旦", "type": "holiday" },
            { "date": "2028-01-08", "name": "元旦调休", "type": "workday" }
          ]
        }
        """;

    private static HolidayApiClient Api(HttpMessageHandler handler, TimeSpan? timeout = null) => new(handler, timeout);

    private static FakeTimeProvider ClockAt(int year, int month, int day) =>
        new(new DateTimeOffset(year, month, day, 10, 0, 0, TimeSpan.FromHours(8)));

    private static FakeTimeProvider DefaultClock() => ClockAt(2026, 11, 20);

    // ---- 临时缓存文件（独立目录，用完清理）----

    private readonly string _cacheDir = Path.Combine(Path.GetTempPath(), "easytodo-holiday-tests-" + Guid.NewGuid().ToString("N"));

    private string NewCachePath()
    {
        Directory.CreateDirectory(_cacheDir);
        return Path.Combine(_cacheDir, "holidays-cache.json");
    }

    public void Dispose()
    {
        try { Directory.Delete(_cacheDir, recursive: true); } catch (IOException) { }
    }

    // ---- API 拉取映射与降级（原有用例在新策略下的复核）----

    [Fact]
    public async Task Api_data_maps_holiday_and_workday()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Json(ApiJson)));
        var calendar = new HolidayCalendar(null, Api(handler), clock: DefaultClock());

        (await calendar.EnsureYearAsync(2028)).ShouldBeTrue();

        // type=holiday → 放假日；type=workday（周六）→ 调休上班日；普通周六 → 休息日
        calendar.IsWorkday(new(2028, 1, 1)).ShouldBeFalse();  // 元旦（周日）
        calendar.IsWorkday(new(2028, 1, 8)).ShouldBeTrue();   // 调休上班（周六）
        calendar.IsWorkday(new(2028, 1, 5)).ShouldBeTrue();   // 普通工作日
        calendar.IsWorkday(new(2028, 1, 15)).ShouldBeFalse(); // 普通周六

        calendar.GetKind(new(2028, 1, 1)).ShouldBe(HolidayKind.Holiday);
        calendar.GetKind(new(2028, 1, 8)).ShouldBe(HolidayKind.AdjustedWorkday);
        calendar.GetKind(new(2028, 1, 5)).ShouldBe(HolidayKind.None);
        calendar.GetKind(new(2028, 1, 15)).ShouldBe(HolidayKind.None);
    }

    [Fact]
    public async Task Fresh_year_is_not_refetched_within_validity()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Json(ApiJson)));
        var calendar = new HolidayCalendar(null, Api(handler), clock: DefaultClock()); // 今天 2026-11-20

        (await calendar.EnsureYearAsync(2028)).ShouldBeTrue();
        (await calendar.EnsureYearAsync(2028)).ShouldBeTrue();
        handler.Calls.ShouldBe(1); // 今天 < LastHoliday(2028-01-02) → 有效期内不重拉
        calendar.GetKind(new(2028, 1, 1)).ShouldBe(HolidayKind.Holiday); // 数据仍在
    }

    [Fact]
    public async Task Today_on_last_holiday_refetches()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Json(ApiJson)));
        var calendar = new HolidayCalendar(null, Api(handler), clock: ClockAt(2028, 1, 2)); // 今天 == LastHoliday

        (await calendar.EnsureYearAsync(2028)).ShouldBeTrue();
        (await calendar.EnsureYearAsync(2028)).ShouldBeTrue();
        handler.Calls.ShouldBe(2); // 用户口径：今天刚好是最后一个放假日期 → 重新拉取
    }

    [Fact]
    public async Task Today_past_last_holiday_refetches()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Json(ApiJson)));
        var calendar = new HolidayCalendar(null, Api(handler), clock: ClockAt(2028, 1, 3)); // 今天 > LastHoliday

        (await calendar.EnsureYearAsync(2028)).ShouldBeTrue();
        (await calendar.EnsureYearAsync(2028)).ShouldBeTrue();
        handler.Calls.ShouldBe(2);
    }

    [Fact]
    public async Task Api_failure_degrades_to_builtin_data()
    {
        var handler = new FakeHandler((_, _) => throw new HttpRequestException("网络不可用"));
        // 内置 2026 最后放假日期 2026-10-07，时钟拨到其后 → 数据过期 → 拉取失败 → 内置兜底
        var calendar = new HolidayCalendar(HolidayCalendar.BuiltinJson, Api(handler), clock: ClockAt(2026, 12, 1));

        (await calendar.EnsureYearAsync(2026)).ShouldBeTrue(); // 内置 2026 数据兜底
        calendar.GetKind(new(2026, 1, 1)).ShouldBe(HolidayKind.Holiday);
        calendar.IsWorkday(new(2026, 1, 4)).ShouldBeTrue();    // 内置调休上班日
        handler.Calls.ShouldBe(1);
    }

    [Fact]
    public async Task Year_without_any_data_falls_back_to_weekend_judgement()
    {
        var handler = new FakeHandler((_, _) => throw new HttpRequestException("网络不可用"));
        var calendar = new HolidayCalendar(null, Api(handler), clock: DefaultClock());

        (await calendar.EnsureYearAsync(2030)).ShouldBeFalse();
        calendar.IsWorkday(new(2030, 1, 5)).ShouldBeFalse(); // 周六 → 休息日（降级周末判断）
        calendar.IsWorkday(new(2030, 1, 7)).ShouldBeTrue();  // 周一 → 工作日
        calendar.GetKind(new(2030, 1, 5)).ShouldBe(HolidayKind.None);
    }

    [Fact]
    public async Task Failed_year_is_not_refetched_within_retry_window()
    {
        var clock = DefaultClock();
        var handler = new FakeHandler((_, _) => throw new HttpRequestException("网络不可用"));
        var calendar = new HolidayCalendar(null, Api(handler), clock: clock);

        (await calendar.EnsureYearAsync(2030)).ShouldBeFalse();
        (await calendar.EnsureYearAsync(2030)).ShouldBeFalse();
        handler.Calls.ShouldBe(1); // 60 秒内不重试，离线时不反复等超时

        clock.Advance(TimeSpan.FromSeconds(61));
        (await calendar.EnsureYearAsync(2030)).ShouldBeFalse();
        handler.Calls.ShouldBe(2); // 注入时钟拨过重试窗 → 再次尝试
    }

    [Fact]
    public async Task Nonzero_code_treated_as_failure()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Json("""{"code":404,"msg":"not found","data":null}""")));
        var calendar = new HolidayCalendar(null, Api(handler), clock: DefaultClock());

        (await calendar.EnsureYearAsync(2030)).ShouldBeFalse();
    }

    [Fact]
    public async Task Timeout_degrades_instead_of_crashing()
    {
        var handler = new FakeHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct); // 模拟慢接口，10s 默认超时太长，客户端注入短超时
            return Json(ApiJson);
        });
        var calendar = new HolidayCalendar(null, Api(handler, TimeSpan.FromMilliseconds(300)), clock: DefaultClock());

        (await calendar.EnsureYearAsync(2030)).ShouldBeFalse(); // 超时 → 降级周末判断，不抛错
    }

    // ---- 落盘缓存 + 有效期（跨会话）----

    [Fact]
    public async Task Cache_roundtrip_valid_year_skips_network_after_restart()
    {
        var cachePath = NewCachePath();
        var handler = new FakeHandler((_, _) => Task.FromResult(Json(ApiJson)));
        var first = new HolidayCalendar(null, Api(handler), cachePath, DefaultClock());

        (await first.EnsureYearAsync(2028)).ShouldBeTrue();
        handler.Calls.ShouldBe(1);
        File.Exists(cachePath).ShouldBeTrue("拉取成功后应写盘缓存");

        // 「重启」：新实例 + 坏 handler（一旦被调用即抛）→ 有效期内（今天 < LastHoliday）直接用缓存，零网络
        var offline = new FakeHandler((_, _) => throw new HttpRequestException("不应发起请求"));
        var second = new HolidayCalendar(null, Api(offline), cachePath, DefaultClock());
        (await second.EnsureYearAsync(2028)).ShouldBeTrue();
        offline.Calls.ShouldBe(0);
        second.GetKind(new(2028, 1, 1)).ShouldBe(HolidayKind.Holiday);
        second.GetKind(new(2028, 1, 8)).ShouldBe(HolidayKind.AdjustedWorkday);
    }

    [Fact]
    public async Task Cached_expired_year_refetches_across_restart()
    {
        var cachePath = NewCachePath();
        var handler = new FakeHandler((_, _) => Task.FromResult(Json(ApiJson)));
        var first = new HolidayCalendar(null, Api(handler), cachePath, ClockAt(2028, 1, 2));
        (await first.EnsureYearAsync(2028)).ShouldBeTrue();
        handler.Calls.ShouldBe(1);

        // 重启后仍停在过期日（今天 >= LastHoliday）→ 跨会话也要重新拉取
        var handler2 = new FakeHandler((_, _) => Task.FromResult(Json(ApiJson)));
        var second = new HolidayCalendar(null, Api(handler2), cachePath, ClockAt(2028, 1, 2));
        (await second.EnsureYearAsync(2028)).ShouldBeTrue();
        handler2.Calls.ShouldBe(1);
    }

    // ---- 手动刷新：一天一次额度 ----

    [Fact]
    public async Task Manual_refresh_forces_fetch_and_is_once_per_day()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Json(ApiJson)));
        var calendar = new HolidayCalendar(null, Api(handler), clock: DefaultClock());

        // 即使数据仍在有效期内也强制拉取（绕过有效期判断）
        (await calendar.ManualRefreshAsync(2028)).ShouldBe(ManualFetchResult.Success);
        handler.Calls.ShouldBe(1);

        // 当天第二次 → AlreadyFetchedToday，不发请求
        (await calendar.ManualRefreshAsync(2028)).ShouldBe(ManualFetchResult.AlreadyFetchedToday);
        handler.Calls.ShouldBe(1);
    }

    [Fact]
    public async Task Manual_refresh_failure_still_consumes_daily_quota()
    {
        var handler = new FakeHandler((_, _) => throw new HttpRequestException("网络不可用"));
        var calendar = new HolidayCalendar(HolidayCalendar.BuiltinJson, Api(handler), clock: ClockAt(2026, 12, 1));

        (await calendar.ManualRefreshAsync(2026)).ShouldBe(ManualFetchResult.Failed);
        handler.Calls.ShouldBe(1);

        (await calendar.ManualRefreshAsync(2026)).ShouldBe(ManualFetchResult.AlreadyFetchedToday); // 失败也消耗当日额度
        handler.Calls.ShouldBe(1);

        // Failed 保留现有数据（内置 2026 兜底不受影响）
        calendar.GetKind(new(2026, 1, 1)).ShouldBe(HolidayKind.Holiday);
    }

    [Fact]
    public async Task Manual_refresh_success_persists_and_survives_restart()
    {
        var cachePath = NewCachePath();
        var handler = new FakeHandler((_, _) => Task.FromResult(Json(ApiJson)));
        var calendar = new HolidayCalendar(null, Api(handler), cachePath, DefaultClock());

        (await calendar.ManualRefreshAsync(2028)).ShouldBe(ManualFetchResult.Success);
        handler.Calls.ShouldBe(1);
        File.Exists(cachePath).ShouldBeTrue();

        // 重启：lastManualFetch（yyyy-MM-dd）== 今天 → AlreadyFetchedToday，不发请求；缓存数据仍可读
        var offline = new FakeHandler((_, _) => throw new HttpRequestException("不应发起请求"));
        var restarted = new HolidayCalendar(null, Api(offline), cachePath, DefaultClock());
        (await restarted.ManualRefreshAsync(2028)).ShouldBe(ManualFetchResult.AlreadyFetchedToday);
        offline.Calls.ShouldBe(0);
        (await restarted.EnsureYearAsync(2028)).ShouldBeTrue(); // 当天已在额度内且数据新鲜
        offline.Calls.ShouldBe(0);
        restarted.GetKind(new(2028, 1, 8)).ShouldBe(HolidayKind.AdjustedWorkday);
    }

    // ---- 坏缓存文件收敛（INV-002）----

    [Theory]
    [InlineData("{ 这不是 JSON [[[]")]
    [InlineData("[1, 2, 3]")]
    [InlineData("{ \"years\": \"不是对象\" }")]
    public async Task Corrupt_cache_file_discarded_not_crash(string badContent)
    {
        var cachePath = NewCachePath();
        File.WriteAllText(cachePath, badContent);

        var handler = new FakeHandler((_, _) => Task.FromResult(Json(ApiJson)));
        var calendar = new HolidayCalendar(null, Api(handler), cachePath, DefaultClock());

        calendar.Warnings.ShouldContain(w => w.Contains("缓存")); // 逐条 warning，不抛错
        (await calendar.EnsureYearAsync(2028)).ShouldBeTrue();    // 坏缓存丢弃后照常走 API
        handler.Calls.ShouldBe(1);
    }
}
