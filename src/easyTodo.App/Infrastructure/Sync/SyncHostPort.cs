namespace easyTodo.App.Infrastructure.Sync;

/// <summary>本机同步地址的显示与端口校验（纯函数）。</summary>
public static class SyncHostPort
{
    public static bool TryParse(string? text, out int port) =>
        int.TryParse(text?.Trim(), out port) && port is >= 1 and <= 65535;

    public static string Endpoint(string address, int port) => $"{address}:{port}";
}