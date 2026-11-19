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

/// <summary>手动刷新节假日（ManualRefreshAsync）的结果：一天至多一次额度，成功与失败都消耗当日额度。</summary>
public enum ManualFetchResult
{
    /// <summary>拉取成功：该年数据已覆盖并写盘缓存。</summary>
    Success,
    /// <summary>拉取失败/超时/API 空数据：保留现有数据；当日额度已消耗。</summary>
    Failed,
    /// <summary>今天已手动刷新过（lastManualFetch == 今天），不发请求。</summary>
    AlreadyFetchedToday,
}

/// <summary>
/// 法定节假日日历（开发文档 10.4）。
/// 数据源策略（2026-11-20 修订）：官方 API 拉取成功即落盘缓存
/// `%APPDATA%\easyTodo\config\holidays-cache.json`；有效期按该年最后一个放假日期（数据推导）判断——
/// 今天 &lt; LastHoliday 直接用缓存（跨会话），今天 &gt;= LastHoliday 或该年无数据才重新拉取 API。
/// API 失败三级降级：API/缓存 → 内置 2026/2027 + 用户 holidays.json → 周一~周五/周六日判断（由调用方提示 warning）。
/// </summary>
public sealed class HolidayCalendar
{
    /// <summary>内置 2026/2027 官方放假调休数据（国办发明电〔2025〕864 号 / 〔2026〕10 号）：
    /// 缓存与用户 holidays.json 未提供对应年份时兜底，避免全年降级为周末判断（?3）。</summary>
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

    /// <summary>内置官方数据实例（无缓存/无用户 holidays.json 时的默认日历；不落盘、系统时钟）。</summary>
    public static HolidayCalendar Builtin { get; } = new(BuiltinJson);

    /// <summary>某年份的节假日数据。</summary>
    public sealed record YearEntry(HashSet<DateOnly> Holidays, HashSet<DateOnly> AdjustedWorkdays)
    {
        public bool IsWorkday(DateOnly d) =>
            AdjustedWorkdays.Contains(d) || (d.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday && !Holidays.Contains(d));

        public bool IsRestDay(DateOnly d) => !IsWorkday(d);

        /// <summary>该年最后一个放假日期（从 Holidays 推导，不单独存）；无放假日 → null（视为已过期，触发重新拉取）。</summary>
        public DateOnly? LastHoliday => Holidays.Count == 0 ? null : Holidays.Max();
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>官方节假日 API：无数据或数据过期的年份拉取真实数据覆盖，失败降级现有数据。</summary>
    private readonly HolidayApiClient _api;

    /// <summary>API 落盘缓存路径；null（Builtin 实例/部分测试）不读写盘。</summary>
    private readonly string? _cachePath;

    /// <summary>注入时钟（编码约定 TD-1）：有效期判断与失败重试窗一律取此钟，不直接依赖系统时间。</summary>
    private readonly TimeProvider _clock;

    /// <summary>最近一次手动刷新日期（缓存文件顶层 lastManualFetch，yyyy-MM-dd）；手动刷新一天至多一次。</summary>
    private DateOnly? _lastManualFetch;

    /// <summary>拉取失败年份 → 失败时刻（60 秒内不重试，避免离线时反复等待超时；时刻取自注入时钟）。</summary>
    private readonly ConcurrentDictionary<int, DateTimeOffset> _failedAt = new();

    /// <summary>拉取串行闸（ConcurrentDictionary 已保证读写安全，闸只为去重与写盘串行）。</summary>
    private readonly SemaphoreSlim _apiGate = new(1, 1);

    private static readonly TimeSpan FetchRetryAfter = TimeSpan.FromSeconds(60);

    private readonly ConcurrentDictionary<int, YearEntry> _entries = [];
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>
    /// json：降级兜底数据（用户 holidays.json 或内置 BuiltinJson），可空。
    /// cachePath：API 落盘缓存（holidays-cache.json）；null 则不读写盘。缓存与 holidays.json 同构 +
    /// 顶层可选 lastManualFetch；加载收敛式（INV-002）：坏文件丢弃仅 warning 不崩，同年数据覆盖 json/内置（API 血统优先）。
    /// clock：注入时钟，默认系统时间。
    /// </summary>
    public HolidayCalendar(string? json = null, HolidayApiClient? apiClient = null, string? cachePath = null, TimeProvider? clock = null)
    {
        _api = apiClient ?? new HolidayApiClient();
        _cachePath = cachePath;
        _clock = clock ?? TimeProvider.System;
        var warnings = new List<string>();
        Warnings = warnings;

        if (!string.IsNullOrWhiteSpace(json))
            LoadJson(json, warnings);

        if (cachePath is not null)
            LoadCache(cachePath, warnings);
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

    private void LoadJson(string json, List<string> warnings)
    {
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

            LoadYears(years, "holidays.json", warnings);
        }
        catch (JsonException ex)
        {
            warnings.Add($"holidays.json 不是合法 JSON（{ex.Message}），降级为周一~周五判断");
        }
    }

    /// <summary>解析 years 对象（holidays.json 与缓存文件同构，共用）；坏条目逐条丢弃不崩溃（INV-002）。</summary>
    private void LoadYears(JsonElement years, string source, List<string> warnings)
    {
        foreach (var year in years.EnumerateObject())
        {
            if (!int.TryParse(year.Name, out var y) || year.Value.ValueKind != JsonValueKind.Object)
            {
                warnings.Add($"{source} 年份条目「{year.Name}」无效，已丢弃");
                continue;
            }

            var holidays = ReadDates(year.Value, "holidays");
            var workdays = ReadDates(year.Value, "workdays");
            if (holidays is null || workdays is null)
            {
                warnings.Add($"{source} 年份 {y} 的 holidays/workdays 不是数组，已丢弃");
                continue;
            }

            _entries[y] = new YearEntry(holidays, workdays);
        }
    }

    /// <summary>
    /// 加载 API 落盘缓存（与 holidays.json 同构 + 顶层可选 lastManualFetch）。
    /// 收敛式（INV-002）：文件缺失跳过、坏 JSON/坏结构/读失败 → 丢弃该文件内容仅 warning，绝不崩溃。
    /// </summary>
    private void LoadCache(string path, List<string> warnings)
    {
        string text;
        try
        {
            if (!File.Exists(path)) return;
            text = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warnings.Add($"节假日缓存 {Path.GetFileName(path)} 读取失败（{ex.Message}），忽略缓存内容");
            return;
        }

        if (string.IsNullOrWhiteSpace(text)) return;
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                warnings.Add($"节假日缓存 {Path.GetFileName(path)} 结构不对（根不是对象），已丢弃缓存内容");
                return;
            }

            if (root.TryGetProperty("lastManualFetch", out var lmf) &&
                lmf.ValueKind == JsonValueKind.String &&
                DateOnly.TryParse(lmf.GetString(), out var lastManual))
            {
                _lastManualFetch = lastManual;
            }

            if (root.TryGetProperty("years", out var years))
            {
                if (years.ValueKind == JsonValueKind.Object)
                    LoadYears(years, Path.GetFileName(path), warnings); // 缓存覆盖同年 json/内置数据（API 是唯一权威）
                else
                    warnings.Add($"节假日缓存 {Path.GetFileName(path)} 的 years 不是对象，已丢弃缓存年份");
            }
        }
        catch (JsonException ex)
        {
            warnings.Add($"节假日缓存 {Path.GetFileName(path)} 不是合法 JSON（{ex.Message}），已丢弃缓存内容");
        }
    }

    /// <summary>
    /// API 拉取成功后把 _entries 全部年份（holidays/workdays 数组）+ lastManualFetch 原子写盘
    /// （tmp → File.Move overwrite，同 JsonFileStore 套路）。写失败仅 warning 不崩（INV-002）。
    /// </summary>
    private void PersistCache()
    {
        if (_cachePath is null) return;
        try
        {
            var dir = Path.GetDirectoryName(_cachePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            var payload = new
            {
                lastManualFetch = _lastManualFetch?.ToString("yyyy-MM-dd"),
                years = _entries.ToDictionary(
                    kv => kv.Key.ToString(),
                    kv => new
                    {
                        holidays = kv.Value.Holidays.OrderBy(d => d).ToArray(),
                        workdays = kv.Value.AdjustedWorkdays.OrderBy(d => d).ToArray(),
                    }),
            };

            var tmpPath = _cachePath + ".tmp";
            using (var stream = File.Create(tmpPath))
            {
                JsonSerializer.Serialize(stream, payload);
            }

            // 原子替换：杜绝半截缓存文件
            File.Move(tmpPath, _cachePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Console.WriteLine($"[holiday] 节假日缓存写盘失败（{ex.Message}），继续使用内存数据");
        }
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
    /// 确保某年有节假日数据（落盘缓存 + 有效期判断）：该年已有数据且今天早于该年最后一个放假日期
    /// （LastHoliday，从数据推导）→ 有效期内直接用，不拉 API（跨会话由磁盘缓存承担）；
    /// 今天 &gt;= LastHoliday 或该年无数据 → 拉取 https://api.apisbo.com/holidays/year/{year}（10 秒超时）
    /// 并以 API 数据覆盖该年 + 存盘（API 是唯一权威，内置 2026/2027 与用户 holidays.json 只是降级兜底）。
    /// 失败/超时保留现有数据 + 60 秒失败重试窗；API 返回空数据同样保留现有数据并给 60 秒冷却。
    /// 返回该年当前是否有可用数据；绝不抛错（INV-002 收敛式，调用方取消除外）。
    /// </summary>
    public async Task<bool> EnsureYearAsync(int year, CancellationToken ct = default)
    {
        var today = Today();
        if (IsFresh(year, today)) return true;
        if (InFailureWindow(year)) return _entries.ContainsKey(year);

        await _apiGate.WaitAsync(ct);
        try
        {
            if (IsFresh(year, today)) return true; // 等闸期间别人拉完了
            if (InFailureWindow(year)) return _entries.ContainsKey(year);
            try
            {
                var entries = await _api.FetchYearAsync(year, ct);
                _failedAt.TryRemove(year, out _);

                if (entries.Count == 0)
                {
                    // 官方安排未发布等场景：保留现有数据，60 秒冷却避免反复打接口
                    _failedAt[year] = _clock.GetLocalNow();
                    Console.WriteLine($"[holiday] API 返回 {year} 年数据为空，保留现有节假日数据（内置/用户配置/缓存），60 秒后再试");
                    return _entries.ContainsKey(year);
                }

                _entries[year] = ToYearEntry(entries);
                PersistCache();
                return true;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // 超时（10 秒 CancelAfter）→ 降级，不重抛
                _failedAt[year] = _clock.GetLocalNow();
                Console.WriteLine($"[holiday] 拉取 {year} 年节假日超时，降级现有数据");
                return _entries.ContainsKey(year);
            }
            catch (Exception ex)
            {
                _failedAt[year] = _clock.GetLocalNow();
                Console.WriteLine($"[holiday] 拉取 {year} 年节假日失败（{ex.GetType().Name}: {ex.Message}），降级现有数据");
                return _entries.ContainsKey(year);
            }
        }
        finally
        {
            _apiGate.Release();
        }
    }

    /// <summary>
    /// 手动刷新某年节假日（设置界面按钮等）：一天一次额度——缓存记录的 lastManualFetch == 今天 →
    /// AlreadyFetchedToday（不发请求）；否则先记录 lastManualFetch=今天（失败也消耗当日额度），
    /// 再强制拉取（绕过有效期判断与失败重试窗）。成功：覆盖该年数据 + 存盘 → Success；
    /// 失败/空数据：保留现有数据 → Failed。绝不抛错（INV-002 收敛式，调用方取消除外）。
    /// </summary>
    public async Task<ManualFetchResult> ManualRefreshAsync(int year, CancellationToken ct = default)
    {
        var today = Today();
        if (_lastManualFetch == today)
            return ManualFetchResult.AlreadyFetchedToday;
        _lastManualFetch = today; // 先记录：失败也消耗当日额度

        await _apiGate.WaitAsync(ct);
        try
        {
            try
            {
                var entries = await _api.FetchYearAsync(year, ct);
                _failedAt.TryRemove(year, out _);

                if (entries.Count == 0)
                {
                    Console.WriteLine($"[holiday] 手动刷新 {year} 年：API 返回空数据，保留现有节假日数据");
                    return ManualFetchResult.Failed;
                }

                _entries[year] = ToYearEntry(entries);
                PersistCache();
                Console.WriteLine($"[holiday] 手动刷新 {year} 年成功，已更新节假日缓存");
                return ManualFetchResult.Success;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                _failedAt[year] = _clock.GetLocalNow();
                Console.WriteLine($"[holiday] 手动刷新 {year} 年超时，保留现有数据");
                return ManualFetchResult.Failed;
            }
            catch (Exception ex)
            {
                _failedAt[year] = _clock.GetLocalNow();
                Console.WriteLine($"[holiday] 手动刷新 {year} 年失败（{ex.GetType().Name}: {ex.Message}），保留现有数据");
                return ManualFetchResult.Failed;
            }
        }
        finally
        {
            _apiGate.Release();
        }
    }

    private DateOnly Today() => DateOnly.FromDateTime(_clock.GetLocalNow().LocalDateTime);

    /// <summary>有效期判断：该年有数据且今天 &lt; 最后一个放假日期 → 缓存有效不拉 API；无数据/无放假日/到期 → 过期。</summary>
    private bool IsFresh(int year, DateOnly today) =>
        _entries.TryGetValue(year, out var e) && e.LastHoliday is { } last && today < last;

    /// <summary>失败重试窗：60 秒内不重试，离线时不反复白等超时（时刻取注入时钟）。</summary>
    private bool InFailureWindow(int year) =>
        _failedAt.TryGetValue(year, out var failed) && _clock.GetLocalNow() - failed < FetchRetryAfter;

    private static YearEntry ToYearEntry(IReadOnlyList<HolidayApiClient.HolidayEntry> entries)
    {
        var holidays = entries
            .Where(e => string.Equals(e.Type, "holiday", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Date).ToHashSet();
        var workdays = entries
            .Where(e => string.Equals(e.Type, "workday", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Date).ToHashSet();
        return new YearEntry(holidays, workdays);
    }
}
