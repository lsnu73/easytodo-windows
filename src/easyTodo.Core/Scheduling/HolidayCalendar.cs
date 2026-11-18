using System.Text.Json;
using System.Text.Json.Serialization;

namespace easyTodo.Core.Scheduling;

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

    private readonly Dictionary<int, YearEntry> _entries = [];
    public IReadOnlyList<string> Warnings { get; } = [];

    public HolidayCalendar(string? json = null)
    {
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
}
