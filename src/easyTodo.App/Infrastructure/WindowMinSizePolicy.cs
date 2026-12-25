namespace easyTodo.App.Infrastructure;

/// <summary>
/// 窗口最小尺寸策略（纯函数）：期望下限 365.5×500.5，但不得超过当前屏幕工作区，
/// 避免高缩放比或小屏幕上窗口化后的最小高度超过屏幕高度。
/// </summary>
public static class WindowMinSizePolicy
{
    public const double RequestedMinWidth = 365.5;
    public const double RequestedMinHeight = 500.5;
    public const double ScreenMargin = 40;
    public const double FloorSize = 320;

    public static (double Width, double Height) Compute(double workAreaWidth, double workAreaHeight)
    {
        if (!(workAreaWidth > 0) || !(workAreaHeight > 0))
            return (RequestedMinWidth, RequestedMinHeight);
        var maxWidth = Math.Min(workAreaWidth, Math.Max(FloorSize, workAreaWidth - ScreenMargin));
        var maxHeight = Math.Min(workAreaHeight, Math.Max(FloorSize, workAreaHeight - ScreenMargin));
        return (Math.Min(RequestedMinWidth, maxWidth), Math.Min(RequestedMinHeight, maxHeight));
    }
}
