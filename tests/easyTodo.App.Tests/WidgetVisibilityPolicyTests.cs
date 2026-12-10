using easyTodo.App.Infrastructure;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

/// <summary>桌面组件可见性/层级判定的纯函数回归（Win+D 显示桌面期间一律显示）。</summary>
public sealed class WidgetVisibilityPolicyTests
{
    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(false, true, false, true)]
    [InlineData(false, false, true, true)]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, false, true)]
    [InlineData(true, false, true, true)]
    public void Should_show_covers_desktop_foreground_and_show_desktop(
        bool showInOtherApps, bool foregroundIsDesktop, bool showingDesktop, bool expected)
    {
        WidgetVisibilityPolicy.ShouldShow(showInOtherApps, foregroundIsDesktop, showingDesktop).ShouldBe(expected);
    }

    [Theory]
    [InlineData(false, false, false, true)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(true, false, false, false)]
    public void Defer_hide_only_when_widget_should_stay_hidden(
        bool showInOtherApps, bool foregroundIsDesktop, bool showingDesktop, bool expected)
    {
        WidgetVisibilityPolicy.ShouldDeferHide(showInOtherApps, foregroundIsDesktop, showingDesktop).ShouldBe(expected);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    public void Raise_back_only_when_visible_and_desktop_is_not_being_shown(
        bool visible, bool showingDesktop, bool expected)
    {
        WidgetVisibilityPolicy.ShouldRaise(visible, showingDesktop).ShouldBe(expected);
    }

    [Fact]
    public void Show_desktop_keeps_widget_visible_while_foreground_is_still_an_app()
    {
        // Win+D 不发前台事件、前台句柄也不变：只靠显示桌面状态补齐可见性
        WidgetVisibilityPolicy.ShouldShow(showInOtherApps: false, foregroundIsDesktop: false, showingDesktop: true)
            .ShouldBeTrue();
        WidgetVisibilityPolicy.ShouldDeferHide(showInOtherApps: false, foregroundIsDesktop: false, showingDesktop: true)
            .ShouldBeFalse();
    }
}
