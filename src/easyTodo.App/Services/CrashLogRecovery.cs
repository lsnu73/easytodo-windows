using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using Serilog;

namespace easyTodo.App.Services;

/// <summary>
/// 会话状态标记与系统崩溃记录导入：
/// Environment.FailFast / 原生崩溃 / 强制结束不会触发托管未处理异常事件，也不会执行 finally，
/// 只能在下次启动时根据会话标记发现上次未正常退出，并把 Windows 事件日志里的崩溃堆栈写入应用日志。
/// </summary>
public static class CrashLogRecovery
{
    private const string MarkerFileName = "session.open";
    private static readonly string MarkerPath = Path.Combine(AppLogging.LogDirectory, MarkerFileName);

    /// <summary>启动时调用：检查上次是否异常退出并导入系统崩溃记录，然后写入本次会话标记。</summary>
    /// <returns>本次是否成功写入会话标记（成功才允许正常退出时清理）。</returns>
    public static bool BeginSession()
    {
        try
        {
            if (File.Exists(MarkerPath))
            {
                var startedAt = ReadMarker();
                Log.Warning("上次运行未正常退出，上次启动时间 {StartedAt}；可能是进程崩溃、强制结束或断电",
                    startedAt.ToLocalTime());
                ImportSystemCrashEvents(startedAt);
            }

            File.WriteAllText(MarkerPath, DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            return true;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "记录会话启动状态失败");
            return false;
        }
    }

    /// <summary>正常退出时清理会话标记；下次启动没有标记就不报告异常退出。</summary>
    public static void EndSession()
    {
        try
        {
            if (File.Exists(MarkerPath)) File.Delete(MarkerPath);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "清理会话状态失败");
        }
    }

    /// <summary>系统事件日志查询（纯函数）：只取上次会话开始之后的 .NET Runtime / Application Error 事件。</summary>
    public static string BuildCrashQuery(DateTimeOffset since)
    {
        var sinceUtc = since.UtcDateTime.AddMinutes(-1)
            .ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
        return "*[System[TimeCreated[@SystemTime >= '" + sinceUtc + "'] and " +
               "(Provider[@Name='.NET Runtime'] or Provider[@Name='Application Error'])]]";
    }

    /// <summary>解析会话标记时间（纯函数）；坏内容回退到指定的兜底时间。</summary>
    public static DateTimeOffset ParseMarker(string text, DateTimeOffset fallback) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var value)
            ? value
            : fallback;

    private static DateTimeOffset ReadMarker()
    {
        var text = File.ReadAllText(MarkerPath);
        return ParseMarker(text, File.GetLastWriteTimeUtc(MarkerPath));
    }

    private static void ImportSystemCrashEvents(DateTimeOffset since)
    {
        try
        {
            var query = new EventLogQuery("Application", PathType.LogName, BuildCrashQuery(since));
            using var reader = new EventLogReader(query);
            var reportedProviders = new HashSet<string>(StringComparer.Ordinal);
            for (EventRecord? entry = reader.ReadEvent(); entry is not null; entry = reader.ReadEvent())
            {
                using (entry)
                {
                    if (entry.ProviderName is not (".NET Runtime" or "Application Error")) continue;
                    var message = SafeFormat(entry);
                    if (!message.Contains("easyTodo", StringComparison.OrdinalIgnoreCase)) continue;
                    // WER 会为同一次崩溃写多条事件；每个来源只记录最近一条，避免日志刷屏。
                    if (!reportedProviders.Add(entry.ProviderName!)) continue;
                    Log.Error("系统记录了上次运行崩溃：来源 {Provider}，事件 {EventId}{NewLine}{Message}",
                        entry.ProviderName, entry.Id, Environment.NewLine, message);
                }
            }
            if (reportedProviders.Count == 0)
                Log.Warning("未在系统事件日志中找到 easyTodo 的崩溃记录（可能被强制结束、断电或事件日志被清理）");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "读取系统崩溃事件失败，可在 Windows 事件查看器的「应用程序」日志中查找 easyTodo.App.exe");
        }
    }

    private static string SafeFormat(EventRecord entry)
    {
        try
        {
            return entry.FormatDescription() ?? "";
        }
        catch (Exception ex)
        {
            return $"（事件 {entry.Id} 详情读取失败：{ex.Message}）";
        }
    }
}