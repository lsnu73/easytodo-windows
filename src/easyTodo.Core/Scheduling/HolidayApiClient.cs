using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace easyTodo.Core.Scheduling;

/// <summary>
/// 官方节假日 API 客户端：GET https://api.apisbo.com/holidays/year/{年份}
/// 响应 { code, msg, data: [ { date, name, type: holiday|workday } ] }，
/// type=holiday 为法定放假日、type=workday 为调休上班日（原本应放假需上班）。
/// 超时 10 秒；网络失败/超时/非 0 code 由调用方（HolidayCalendar）降级到内置/用户数据，永不崩溃（INV-002）。
/// </summary>
public sealed class HolidayApiClient
{
    public const string BaseUrl = "https://api.apisbo.com/holidays/year/";

    /// <summary>单条节假日数据（date 已解析为 DateOnly，坏条目直接丢弃）。</summary>
    public sealed record HolidayEntry(DateOnly Date, string Name, string Type);

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly HttpClient _http;
    private readonly TimeSpan _timeout;

    /// <summary>handler/timeout 可注入（测试用假 handler 与短超时）；生产用默认 10 秒。</summary>
    public HolidayApiClient(HttpMessageHandler? handler = null, TimeSpan? timeout = null)
    {
        _timeout = timeout ?? DefaultTimeout;
        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _http.Timeout = _timeout;
    }

    private sealed record ApiEnvelope(int Code, string Msg, List<ApiHoliday>? Data);

    private sealed record ApiHoliday(string Date, string Name, string Type);

    /// <summary>拉取某年官方节假日数据；失败/超时/非 0 code 抛异常，由调用方降级。</summary>
    public async Task<IReadOnlyList<HolidayEntry>> FetchYearAsync(int year, CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(_timeout);
        using var resp = await _http.GetAsync($"{BaseUrl}{year}", cts.Token);
        resp.EnsureSuccessStatusCode();

        var envelope = await resp.Content.ReadFromJsonAsync<ApiEnvelope>(JsonOptions, cts.Token)
                       ?? throw new InvalidOperationException($"节假日 API 响应为空（{year}）");
        if (envelope.Code != 0)
            throw new InvalidOperationException($"节假日 API 返回失败：code={envelope.Code}, msg={envelope.Msg}");

        var list = envelope.Data ?? [];
        var result = new List<HolidayEntry>(list.Count);
        foreach (var item in list)
        {
            if (!DateOnly.TryParse(item.Date, out var date)) continue; // 收敛：坏条目丢弃不崩溃
            result.Add(new HolidayEntry(date, item.Name ?? "", item.Type ?? ""));
        }
        return result;
    }
}
