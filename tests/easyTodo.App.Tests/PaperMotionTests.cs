using easyTodo.App.Infrastructure;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

public class PaperMotionTests
{
    [Fact]
    public void Standard_duration_matches_todo_sheet_switch_speed()
    {
        PaperMotion.StandardDuration.ShouldBe(TimeSpan.FromMilliseconds(300));
    }
}
