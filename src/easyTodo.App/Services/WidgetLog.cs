using System.IO;

namespace easyTodo.App.Services;

/// <summary>
/// 桌面组件可见性/胶囊定位诊断日志（任务5⑤⑥ 插桩，定位后移除）：
/// 追加写 %APPDATA%\easyTodo\logs\widget.log，超 256KB 重建防无限增长；失败静默不影响功能。
/// 诊断日志行豁免 TimeProvider 约定（见 architecture 编码约定）。
/// </summary>
internal static class WidgetLog
{
    private static readonly object Gate = new();
    private static string? _path;

    internal static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                _path ??= Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "easyTodo", "logs", "widget.log");
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                if (File.Exists(_path) && new FileInfo(_path).Length > 256 * 1024) File.Delete(_path);
                File.AppendAllText(_path, $"{DateTimeOffset.Now:HH:mm:ss.fff} {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // 日志失败不影响组件功能
        }
    }
}
