using Serilog;

namespace easyTodo.App.Services;

/// <summary>
/// 桌面组件诊断日志入口，统一写入 Serilog 运行日志。
/// </summary>
internal static class WidgetLog
{
    internal static void Write(string message) => Log.Debug("Widget {Message}", message);
}
