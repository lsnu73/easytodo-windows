namespace easyTodo.App.Services;

/// <summary>重启命令行约定与启动方式构造（纯函数）。</summary>
public static class AppRestart
{
    public const string RestartArgument = "--restart";

    public static bool IsRestartRequested(IEnumerable<string> args) =>
        args.Any(arg => string.Equals(arg, RestartArgument, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// 生成重启子进程的启动命令。通过 dotnet 运行时启动（开发环境）时需要带上入口程序集路径；
    /// 已发布的 exe 直接追加重启参数。
    /// </summary>
    public static (string FileName, string Arguments) BuildCommand(string processPath, string? entryAssemblyPath)
    {
        if (string.IsNullOrWhiteSpace(processPath))
            throw new ArgumentException("进程路径不能为空", nameof(processPath));

        var fileName = Path.GetFileNameWithoutExtension(processPath);
        if (string.Equals(fileName, "dotnet", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(entryAssemblyPath))
            return (processPath, $"\"{entryAssemblyPath}\" {RestartArgument}");

        return (processPath, RestartArgument);
    }
}