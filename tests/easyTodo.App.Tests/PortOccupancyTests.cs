using System.Buffers.Binary;
using easyTodo.App.Infrastructure.Sync;
using easyTodo.Core.Updates;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

public sealed class PortOccupancyTests
{
    private static byte[] Table(params (int Port, int Pid)[] rows)
    {
        var buffer = new byte[4 + rows.Length * TcpOwnerTableParser.RowSize];
        BinaryPrimitives.WriteInt32LittleEndian(buffer, rows.Length);
        for (var i = 0; i < rows.Length; i++)
        {
            var offset = 4 + i * TcpOwnerTableParser.RowSize;
            // 本地端口以网络字节序存放
            buffer[offset + 8] = (byte)(rows[i].Port >> 8);
            buffer[offset + 9] = (byte)(rows[i].Port & 0xFF);
            BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(offset + 20, 4), rows[i].Pid);
        }
        return buffer;
    }

    [Fact]
    public void Parser_reads_port_in_network_byte_order_and_pid_in_host_order()
    {
        var parsed = TcpOwnerTableParser.Parse(Table((58080, 1234), (80, 4)));

        parsed.Count.ShouldBe(2);
        parsed[0].ShouldBe(new TcpConnectionOwner(58080, 1234));
        parsed[1].ShouldBe(new TcpConnectionOwner(80, 4));
    }

    [Fact]
    public void Parser_stops_at_truncated_row()
    {
        var buffer = Table((58080, 1234), (443, 99));
        Array.Resize(ref buffer, 4 + TcpOwnerTableParser.RowSize);

        TcpOwnerTableParser.Parse(buffer).ShouldBe([new TcpConnectionOwner(58080, 1234)]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void Parser_returns_empty_for_short_buffers(int size)
    {
        TcpOwnerTableParser.Parse(new byte[size]).ShouldBeEmpty();
    }

    [Fact]
    public void Parser_returns_empty_for_zero_rows()
    {
        TcpOwnerTableParser.Parse(Table()).ShouldBeEmpty();
    }

    [Fact]
    public void Parser_ignores_negative_count()
    {
        var buffer = new byte[16];
        BinaryPrimitives.WriteInt32LittleEndian(buffer, -3);

        TcpOwnerTableParser.Parse(buffer).ShouldBeEmpty();
    }

    [Fact]
    public void Available_port_text_says_can_use()
    {
        var result = new PortOccupancyResult(PortOccupancyStatus.Available);
        result.CanUse.ShouldBeTrue();
        PortOccupancyText.Describe(58080, result).ShouldBe("端口 58080 可用");
    }

    [Fact]
    public void Self_occupied_port_still_usable()
    {
        var result = new PortOccupancyResult(PortOccupancyStatus.UsedBySelf, 42, "easyTodo");
        result.CanUse.ShouldBeTrue();
        PortOccupancyText.Describe(58080, result).ShouldContain("easyTodo");
    }

    [Fact]
    public void Occupied_by_other_names_the_process_and_blocks()
    {
        var result = new PortOccupancyResult(PortOccupancyStatus.UsedByOther, 900, "chrome");
        result.CanUse.ShouldBeFalse();
        PortOccupancyText.Describe(58080, result).ShouldBe("端口 58080 已被 chrome 占用，请更换端口");
    }

    [Fact]
    public void Occupied_by_unknown_process_uses_generic_wording()
    {
        var result = new PortOccupancyResult(PortOccupancyStatus.UsedByOther);
        result.CanUse.ShouldBeFalse();
        PortOccupancyText.Describe(58080, result).ShouldBe("端口 58080 已被其他程序占用，请更换端口");
    }

    [Fact]
    public void Invalid_port_text_explains_range()
    {
        var result = new PortOccupancyResult(PortOccupancyStatus.InvalidPort);
        result.CanUse.ShouldBeFalse();
        PortOccupancyText.Describe(0, result).ShouldBe("端口必须是 1–65535 的数字");
    }
}

public sealed class UpdateActionTextTests
{
    [Fact]
    public void Idle_shows_check_action() =>
        UpdateActionText.Describe(UpdateActionState.Idle).ShouldBe("检查更新");

    [Fact]
    public void Checking_shows_progress_wording() =>
        UpdateActionText.Describe(UpdateActionState.Checking).ShouldBe("正在检查更新");

    [Fact]
    public void Up_to_date_wording() =>
        UpdateActionText.Describe(UpdateActionState.UpToDate).ShouldBe("当前已是最新版本");

    [Fact]
    public void Available_includes_version() =>
        UpdateActionText.Describe(UpdateActionState.Available, "1.2.4").ShouldBe("更新 v1.2.4");

    [Fact]
    public void Available_without_version_falls_back() =>
        UpdateActionText.Describe(UpdateActionState.Available).ShouldBe("下载更新");

    [Theory]
    [InlineData(0, "正在下载")]
    [InlineData(42, "下载中 42%")]
    [InlineData(100, "下载中 100%")]
    public void Downloading_shows_percentage(int progress, string expected) =>
        UpdateActionText.Describe(UpdateActionState.Downloading, null, progress).ShouldBe(expected);

    [Fact]
    public void Downloaded_asks_to_install() =>
        UpdateActionText.Describe(UpdateActionState.Downloaded).ShouldBe("点击安装");

    [Fact]
    public void Failed_offers_retry() =>
        UpdateActionText.Describe(UpdateActionState.Failed).ShouldBe("检查失败，重试");

    [Fact]
    public void Not_installed_is_explained() =>
        UpdateActionText.Describe(UpdateActionState.NotInstalled).ShouldBe("当前不是安装版");
}
