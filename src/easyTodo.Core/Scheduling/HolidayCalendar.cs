using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace easyTodo.Core.Scheduling;

/// <summary>台历日格角标类型：Holiday=法定放假日（右上角「假」）；AdjustedWorkday=调休上班日（原本应放假需上班，右上角「班」）；None=普通日。</summary>
public enum HolidayKind
{
    None,
    Holiday,
    AdjustedWorkday,
}

/// <summary>
/// 法定节假日日历（开发文档 10.4）。
/// 数据文件 `%APPDATA%\easyTodo\config\holidays.json`，按年份记录放假日期与调休上班日；
/// 目标年份无数据 → 降级为周一~周五 / 周六日判断（由调用方提示 warning）。
/// </summary>
public sealed class HolidayCalendar
{
    /// <summary>内置 2026/2027 官方放假调休数据（国办发明电〔2025〕864 号 / 〔2026〕10 号）：
    /// 用户 holidays.json 未提供对应年份时兜底，避免全年降级为周末判断（?3）。</summary>
    public const string BuiltinJson = """
        {
          "years": {
            "2026": {
              "holidays": [
                "2026-01-01", "2026-01-02", "2026-01-03",
                "2026-02-15", "2026-02-16", "2026-02-17", "2026-02-18", "2026-02-19",
                "2026-02-20", "2026-02-21", "2026-02-22", "2026-02-23",
                "2026-04-04", "2026-04-05", "2026-04-06",
                "2026-05-01", "2026-05-02", "2026-05-03", "2026-05-04", "2026-05-05",
                "2026-06-19", "2026-06-20", "2026-06-21",
                "2026-09-25", "2026-09-26", "2026-09-27",
                "2026-10-01", "2026-10-02", "2026-10-03", "2026-10-04", "2026-10-05",
                "2026-10-06", "2026-10-07"
              ],
              "workdays": ["2026-01-04", "2026-02-14", "2026-02-28", "2026-05-09", "2026-09-20", "2026-10-10"]
            },
            "2027": {
              "holidays": [
                "2027-01-01", "2027-01-02", "2027-01-03",
                "2027-02-05", "2027-02-06", "2027-02-07", "2027-02-08", "2027-02-09",
                "2027-02-10", "2027-02-11", "2027-02-12", "2027-02-13",
                "2027-04-03", "2027-04-04", "2027-04-05",
                "2027-05-01", "2027-05-02", "2027-05-03", "2027-05-04", "2027-05-05",
                "2027-06-09",
                "2027-09-15",
                "2027-10-01", "2027-10-02", "2027-10-03", "2027-10-04", "2027-10-05",
                "2027-10-06", "2027-10-07"
              ],
              "workdays": ["2027-01-31", "2027-02-14", "2027-05-08", "2027-09-26", "2027-10-09"]
            }
          }
        }
        """;

    /// <summary>内置官方数据实例（无用户 holidays.json 时的默认日历）。</summary>
    public static HolidayCalendar Builtin { get; } = new(BuiltinJson);

    /// <summary>某年份的节假日数据。</summary>
    public sealed record YearEntry(HashSet<DateOnly> Holidays, HashSet<DateOnly> AdjustedWorkdays)
    {
        public bool IsWorkday(DateOnly d) =>
            AdjustedWorkdays.Contains(d) || (d.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday && !Holidays.Contains(d));

        public bool IsRestDay(DateOnly d) => !IsWorkday(d);
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>官方节假日 API：无数据年份（含内置覆盖的年份）拉取真实数据覆盖，失败降级现有数据。</summary>
    private readonly HolidayApiClient _api;

    /// <summary>本会话已成功从 API 拉取过的年份（每年至多拉取一次，避免每次渲染都打 API）。</summary>
    private readonly HashSet<int> _apiFetched = [];

    /// <summary>拉取失败年份 → 失败时刻（60 秒内不重试，避免离线时反复等待超时）。</summary>
    private readonly ConcurrentDictionary<int, DateTime> _failedAt = new();

    /// <summary>拉取串行闸（ConcurrentDictionary 已保证读写安全，闸只为去重）。</summary>
    private readonly SemaphoreSlim _apiGate = new(1, 1);

    private static readonly TimeSpan FetchRetryAfter = TimeSpan.FromSeconds(60);

    private readonly ConcurrentDictionary<int, YearEntry> _entries = [];
    public IReadOnlyList<string> Warnings { get; } = [];

    public HolidayCalendar(string? json = null, HolidayApiClient? apiClient = null)
    {
        _api = apiClient ?? new HolidayApiClient();
        var warnings = new List<string>();
        Warnings = warnings;
        if (string.IsNullOrWhiteSpace(json)) return;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("years", out var years) ||
                years.ValueKind != JsonValueKind.Object)
            {
                warnings.Add("holidays.json 结构不对（缺 years 对象），全年降级为周一~周五判断");
                return;
            }

            foreach (var year in years.EnumerateObject())
            {
                if (!int.TryParse(year.Name, out var y) || year.Value.ValueKind != JsonValueKind.Object)
                {
                    warnings.Add($"holidays.json 年份条目「{year.Name}」无效，已丢弃");
                    continue;
                }

                var holidays = ReadDates(year.Value, "holidays");
                var workdays = ReadDates(year.Value, "workdays");
                if (holidays is null || workdays is null)
                {
                    warnings.Add($"holidays.json 年份 {y} 的 holidays/workdays 不是数组，已丢弃");
                    continue;
                }

                _entries[y] = new YearEntry(holidays, workdays);
            }
        }
        catch (JsonException ex)
        {
            warnings.Add($"holidays.json 不是合法 JSON（{ex.Message}），降级为周一~周五判断");
        }
    }

    private static HashSet<DateOnly>? ReadDates(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        var set = new HashSet<DateOnly>();
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && DateOnly.TryParse(item.GetString(), out var d))
                set.Add(d);
        }
        return set;
    }

    public YearEntry? GetYear(int year) => _entries.TryGetValue(year, out var e) ? e : null;

    /// <summary>是否工作日。年份无数据 → 周一~周五（降级）。</summary>
    public bool IsWorkday(DateOnly d) => GetYear(d.Year)?.IsWorkday(d)
                                         ?? d.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday;

    /// <summary>是否休息日（节假日）。年份无数据 → 周六日（降级）。</summary>
    public bool IsRestDay(DateOnly d) => !IsWorkday(d);

    /// <summary>日格角标类型。年份无数据 → None（台历不标）。</summary>
    public HolidayKind GetKind(DateOnly d)
    {
        var entry = GetYear(d.Year);
        if (entry is null) return HolidayKind.None;
        if (entry.AdjustedWorkdays.Contains(d)) return HolidayKind.AdjustedWorkday;
        if (entry.Holidays.Contains(d)) return HolidayKind.Holiday;
        return HolidayKind.None;
    }

    /// <summary>
    /// 确保某年有节假日数据（官方 API 优先）：本会话未拉取过、且距上次失败超 60 秒时，
    /// 拉取 https://api.apisbo.com/holidays/year/{year}（10 秒超时）并以 API 数据覆盖该年
    /// （内置 2026/2027 与用户 holidays.json 只是降级兜底）。失败/超时保留现有数据，无数据则降级周末判断。
    /// 返回该年当前是否有可用数据；绝不抛错（INV-002 收敛式，调用方取消除外）。
    /// </summary>
    public async Task<bool> EnsureYearAsync(int year, CancellationToken ct = default)
    {
        if (_apiFetched.Contains(year)) return _entries.ContainsKey(year);
        if (_failedAt.TryGetValue(year, out var failed) && DateTime.UtcNow - failed < FetchRetryAfter)
            return _entries.ContainsKey(year);

        await _apiGate.WaitAsync(ct);
        try
        {
            if (_apiFetched.Contains(year)) return _entries.ContainsKey(year); // 等闸期间别人拉完了
            try
            {
                var entries = await _api.FetchYearAsync(year, ct);
                _apiFetched.Add(year);
                _failedAt.TryRemove(year, out _);

                if (entries.Count == 0)
                {
                    Console.WriteLine($"[holiday] API 返回 {year} 年数据为空，保留现有节假日数据（内置/用户配置）");
                    return _entries.ContainsKey(year);
                }
                var holidays = entries
                    .Where(e => string.Equals(e.Type, "holiday", StringComparison.OrdinalIgnoreCase))
                    .Select(e => e.Date).ToHashSet();
                var workdays = entries
                    .Where(e => string.Equals(e.Type, "workday", StringComparison.OrdinalIgnoreCase))
                    .Select(e => e.Date).ToHashSet();
                _entries[year] = new YearEntry(holidays, workdays);
                return true;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // 超时（10 秒 CancelAfter）→ 降级，不重抛
                _failedAt[year] = DateTime.UtcNow;
                Console.WriteLine($"[holiday] 拉取 {year} 年节假日超时，降级现有数据");
                return _entries.ContainsKey(year);
            }
            catch (Exception ex)
            {
                _failedAt[year] = DateTime.UtcNow;
                Console.WriteLine($"[holiday] 拉取 {year} 年节假日失败（{ex.GetType().Name}: {ex.Message}），降级现有数据");
                return _entries.ContainsKey(year);
            }
        }
        finally
        {
            _apiGate.Release();
        }
    }
}
