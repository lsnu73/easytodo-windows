using System.Windows;
using easyTodo.App.Services;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

public sealed class AutoStartAndExitReasonTests
{
    [Fact]
    public void Auto_start_quotes_the_published_exe_path()
    {
        AutoStartCommand.BuildCommandLine(@"C:\Program Files\easyTodo\easyTodo.App.exe", @"C:\ignored.dll")
            .ShouldBe("\"C:\\Program Files\\easyTodo\\easyTodo.App.exe\"");
    }

    [Fact]
    public void Auto_start_adds_entry_assembly_when_running_through_dotnet()
    {
        AutoStartCommand.BuildCommandLine(@"C:\Program Files\dotnet\dotnet.exe", @"C:\src\easyTodo.App.dll")
            .ShouldBe("\"C:\\Program Files\\dotnet\\dotnet.exe\" \"C:\\src\\easyTodo.App.dll\"");
    }

    [Fact]
    public void Auto_start_falls_back_to_dotnet_path_without_entry_assembly()
    {
        AutoStartCommand.BuildCommandLine(@"C:\Program Files\dotnet\dotnet.exe", null)
            .ShouldBe("\"C:\\Program Files\\dotnet\\dotnet.exe\"");
    }

    [Fact]
    public void Auto_start_rejects_an_empty_process_path()
    {
        Should.Throw<ArgumentException>(() => AutoStartCommand.BuildCommandLine("  ", @"C:\src\easyTodo.App.dll"));
    }

    [Theory]
    [InlineData(ExitReason.TrayClose, "用户从托盘菜单关闭软件")]
    [InlineData(ExitReason.TrayRestart, "用户从托盘菜单重启软件")]
    [InlineData(ExitReason.UpdateRestart, "安装更新后重启")]
    [InlineData(ExitReason.SaveFailure, "任务保存失败后由用户关闭软件")]
    [InlineData(ExitReason.SecondInstance, "检测到已有实例，本次启动退出")]
    [InlineData(ExitReason.SystemShutdown, "Windows 关机")]
    [InlineData(ExitReason.SystemLogoff, "Windows 注销")]
    [InlineData(ExitReason.UnhandledException, "未处理异常终止")]
    [InlineData(ExitReason.Unknown, "未知原因")]
    public void Exit_reason_maps_to_readable_text(ExitReason reason, string expected)
    {
        ExitReasonText.Describe(reason).ShouldBe(expected);
    }

    [Fact]
    public void Undefined_exit_reason_falls_back_to_unknown_text()
    {
        ExitReasonText.Describe((ExitReason)999).ShouldBe("未知原因");
    }

    [Fact]
    public void Every_exit_reason_has_distinct_text()
    {
        var texts = Enum.GetValues<ExitReason>().Select(ExitReasonText.Describe).ToArray();
        texts.Distinct().Count().ShouldBe(texts.Length);
    }

    [Theory]
    [InlineData(ReasonSessionEnding.Logoff, ExitReason.SystemLogoff)]
    [InlineData(ReasonSessionEnding.Shutdown, ExitReason.SystemShutdown)]
    public void Session_ending_reason_maps_to_exit_reason(ReasonSessionEnding reason, ExitReason expected)
    {
        ExitReasonText.FromSessionEnding(reason).ShouldBe(expected);
    }
}