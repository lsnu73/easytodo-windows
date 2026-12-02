using easyTodo.Sync.Contracts;
using Shouldly;
using Xunit;

namespace easyTodo.Core.Tests;

/// <summary>
/// 骨架冒烟测试：验证测试管线与 Core 引用可用。后续章节以真实单测替换
/// （NaturalTimeParser ≥200 用例、ReminderCalculator、RecurrenceCalculator、TaskRelationValidator、LastWriteWinsResolver、JsonFileStore 收敛）。
/// </summary>
public class SkeletonSmokeTests
{
    [Fact]
    public void SyncOptions_can_be_constructed()
    {
        var options = new SyncOptions();

        options.ShouldNotBeNull();
    }
}
