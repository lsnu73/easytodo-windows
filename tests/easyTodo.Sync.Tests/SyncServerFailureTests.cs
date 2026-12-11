using System.Net.Sockets;
using easyTodo.Sync.Server;
using Shouldly;
using Xunit;

namespace easyTodo.Sync.Tests;

public sealed class SyncServerFailureTests
{
    [Fact]
    public void Access_denied_points_to_port_change_after_restart()
    {
        var message = SyncServerFailure.Describe(new SocketException((int)SocketError.AccessDenied), 58080);

        message.ShouldContain("58080");
        message.ShouldContain("被占用或系统不允许使用");
        message.ShouldContain("修改本机 IP 端口后重启应用");
    }

    [Fact]
    public void Address_already_in_use_is_reported_as_occupied()
    {
        var message = SyncServerFailure.Describe(new SocketException((int)SocketError.AddressAlreadyInUse), 58080);

        message.ShouldContain("58080");
        message.ShouldContain("已被其他程序占用");
    }

    [Fact]
    public void Aggregate_exception_unwraps_to_socket_error()
    {
        var aggregate = new AggregateException(new InvalidOperationException("包装"),
            new SocketException((int)SocketError.AccessDenied));

        SyncServerFailure.Describe(aggregate, 60100)
            .ShouldContain("端口 60100 被占用或系统不允许使用");
    }

    [Fact]
    public void Non_socket_failure_falls_back_to_exception_message()
    {
        SyncServerFailure.Describe(new InvalidOperationException("boom"), 58080)
            .ShouldBe("同步主机启动失败：端口 58080 启动失败（boom），请在「同步连接」中修改本机 IP 端口后重启应用");
    }
}