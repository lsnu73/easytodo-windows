using System.Net.Sockets;

namespace easyTodo.Sync.Server;

/// <summary>
/// 同步主机启动失败的提示文案（纯函数）：把绑定端口的 SocketException 归类为可操作的说明，
/// 引导用户到「同步连接」修改本机端口后重启。
/// </summary>
public static class SyncServerFailure
{
    public static string Describe(Exception exception, int port)
    {
        var socket = FindSocket(exception);
        var reason = socket is null
            ? $"启动失败（{exception.Message}）"
            : socket.SocketErrorCode switch
            {
                SocketError.AccessDenied => "被占用或系统不允许使用",
                SocketError.AddressAlreadyInUse => "已被其他程序占用",
                _ => string.IsNullOrWhiteSpace(socket.Message) ? "启动失败" : $"启动失败（{socket.Message}）",
            };
        return $"同步主机启动失败：端口 {port} {reason}，请在「同步连接」中修改本机 IP 端口后重启应用";
    }

    private static SocketException? FindSocket(Exception? exception)
    {
        while (exception is not null)
        {
            if (exception is SocketException socket) return socket;
            if (exception is AggregateException aggregate)
                return aggregate.Flatten().InnerExceptions
                    .Select(FindSocket)
                    .FirstOrDefault(found => found is not null);
            exception = exception.InnerException;
        }
        return null;
    }
}