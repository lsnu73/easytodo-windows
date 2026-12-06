using System.Reflection;
using Microsoft.Win32;
using Serilog;

namespace easyTodo.App.Services;

/// <summary>
/// 开机自启动：写入当前用户 Run 键（无需管理员权限），并由 settings.json 的 AutoStartEnabled 驱动。
/// </summary>
public sealed class AutoStartService
{
    public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string ValueName = "easyTodo";

    /// <summary>按设置写入或移除启动项；启动时也调用一次，保证程序路径变化后仍指向当前安装位置。</summary>
    public void Apply(bool enabled)
    {
        try
        {
            using var key = enabled
                ? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true)
                : Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key is null) return;

            if (enabled)
            {
                var command = AutoStartCommand.BuildCommandLine(
                    Environment.ProcessPath ?? string.Empty,
                    Assembly.GetEntryAssembly()?.Location);
                if (key.GetValue(ValueName) is string existing && existing == command) return;
                key.SetValue(ValueName, command, RegistryValueKind.String);
                Log.Information("已启用开机自启动，启动命令 {Command}", command);
            }
            else
            {
                if (key.GetValue(ValueName) is null) return;
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                Log.Information("已关闭开机自启动");
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, enabled ? "启用开机自启动失败" : "关闭开机自启动失败");
        }
    }
}

/// <summary>开机自启动命令行构造（纯函数）。</summary>
public static class AutoStartCommand
{
    /// <summary>已发布的 exe 直接引用；通过 dotnet 运行时启动（开发环境）时需要带入口程序集路径。</summary>
    public static string BuildCommandLine(string processPath, string? entryAssemblyPath)
    {
        if (string.IsNullOrWhiteSpace(processPath))
            throw new ArgumentException("进程路径不能为空", nameof(processPath));

        var fileName = Path.GetFileNameWithoutExtension(processPath);
        if (string.Equals(fileName, "dotnet", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(entryAssemblyPath))
            return $"\"{processPath}\" \"{entryAssemblyPath}\"";

        return $"\"{processPath}\"";
    }
}