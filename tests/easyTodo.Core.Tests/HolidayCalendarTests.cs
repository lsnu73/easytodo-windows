using System.Net;
using System.Net.Http;
using System.Text;
using easyTodo.Core.Scheduling;
using Shouldly;
using Xunit;

namespace easyTodo.Core.Tests;

/// <summary>HolidayCalendar：官方节假日 API 拉取映射 / 失败降级 / 角标判定（任务6，INV-002 收敛式）。</summary>
public class HolidayCalendarTests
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

    [Fact]
    public async Task Api_data_maps_holiday_and_workday()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Json(ApiJson)));
        var calendar = new HolidayCalendar(null, new HolidayApiClient(handler));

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
    public async Task Api_fetch_happens_once_per_session()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Json(ApiJson)));
        var calendar = new HolidayCalendar(null, new HolidayApiClient(handler));

        (await calendar.EnsureYearAsync(2028)).ShouldBeTrue();
        (await calendar.EnsureYearAsync(2028)).ShouldBeTrue();
        handler.Calls.ShouldBe(1);
        calendar.GetKind(new(2028, 1, 1)).ShouldBe(HolidayKind.Holiday); // 数据仍在
    }

    [Fact]
    public async Task Api_failure_degrades_to_builtin_data()
    {
        var handler = new FakeHandler((_, _) => throw new HttpRequestException("网络不可用"));
        var calendar = new HolidayCalendar(HolidayCalendar.BuiltinJson, new HolidayApiClient(handler));

        (await calendar.EnsureYearAsync(2026)).ShouldBeTrue(); // 内置 2026 数据兜底
        calendar.GetKind(new(2026, 1, 1)).ShouldBe(HolidayKind.Holiday);
        calendar.IsWorkday(new(2026, 1, 4)).ShouldBeTrue();    // 内置调休上班日
        handler.Calls.ShouldBe(1);
    }

    [Fact]
    public async Task Year_without_any_data_falls_back_to_weekend_judgement()
    {
        var handler = new FakeHandler((_, _) => throw new HttpRequestException("网络不可用"));
        var calendar = new HolidayCalendar(null, new HolidayApiClient(handler));

        (await calendar.EnsureYearAsync(2030)).ShouldBeFalse();
        calendar.IsWorkday(new(2030, 1, 5)).ShouldBeFalse(); // 周六 → 休息日（降级周末判断）
        calendar.IsWorkday(new(2030, 1, 7)).ShouldBeTrue();  // 周一 → 工作日
        calendar.GetKind(new(2030, 1, 5)).ShouldBe(HolidayKind.None);
    }

    [Fact]
    public async Task Failed_year_is_not_refetched_within_retry_window()
    {
        var handler = new FakeHandler((_, _) => throw new HttpRequestException("网络不可用"));
        var calendar = new HolidayCalendar(null, new HolidayApiClient(handler));

        (await calendar.EnsureYearAsync(2030)).ShouldBeFalse();
        (await calendar.EnsureYearAsync(2030)).ShouldBeFalse();
        handler.Calls.ShouldBe(1); // 60 秒内不重试，离线时不反复等超时
    }

    [Fact]
    public async Task Nonzero_code_treated_as_failure()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Json("""{"code":404,"msg":"not found","data":null}""")));
        var calendar = new HolidayCalendar(null, new HolidayApiClient(handler));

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
        var calendar = new HolidayCalendar(null, new HolidayApiClient(handler, TimeSpan.FromMilliseconds(300)));

        (await calendar.EnsureYearAsync(2030)).ShouldBeFalse(); // 超时 → 降级周末判断，不抛错
    }
}
