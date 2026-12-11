using easyTodo.App.Infrastructure.Sync;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

public sealed class SyncHostPortTests
{
    [Fact]
    public void Endpoint_shows_ip_then_port()
    {
        SyncHostPort.Endpoint("192.168.1.23", 58080).ShouldBe("192.168.1.23:58080");
    }

    [Theory]
    [InlineData("58080", 58080)]
    [InlineData(" 60000 ", 60000)]
    [InlineData("1", 1)]
    [InlineData("65535", 65535)]
    public void TryParse_accepts_ports_in_range(string text, int expected)
    {
        SyncHostPort.TryParse(text, out var port).ShouldBeTrue();
        port.ShouldBe(expected);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("65536")]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData(null)]
    public void TryParse_rejects_out_of_range_or_non_numeric(string? text)
    {
        SyncHostPort.TryParse(text, out _).ShouldBeFalse();
    }
}