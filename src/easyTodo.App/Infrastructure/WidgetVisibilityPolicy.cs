namespace easyTodo.App.Infrastructure;

/// <summary>
/// 桌面组件可见性与层级判定的纯函数：把「设置 + 前台是否为桌面 + 是否正在显示桌面」映射成动作。
/// </summary>
public static class WidgetVisibilityPolicy
{
    /// <summary>组件当前是否应显示：显示桌面期间一律显示（Win+D 回来的桌面没有前台事件可判）。</summary>
    public static bool ShouldShow(bool showInOtherApps, bool foregroundIsDesktop, bool showingDesktop) =>
        showInOtherApps || showingDesktop || foregroundIsDesktop;

    /// <summary>是否进入「延迟 2 秒再隐藏」：只有确实该隐藏时才挂起。</summary>
    public static bool ShouldDeferHide(bool showInOtherApps, bool foregroundIsDesktop, bool showingDesktop) =>
        !ShouldShow(showInOtherApps, foregroundIsDesktop, showingDesktop);

    /// <summary>
    /// 是否需要把窗口抬回上层：库在非显示桌面状态下会把注册窗口压到 Z 序最底层，
    /// 显示桌面期间交给库接管，隐藏时抬升无意义。
    /// </summary>
    public static bool ShouldRaise(bool visible, bool showingDesktop) => visible && !showingDesktop;
}
