namespace easyTodo.App.Infrastructure;

/// <summary>
/// 全局界面缩放：以 1280×720 逻辑像素为设计基准，窗口大于基准时整体等比放大，
/// 使 2560×1600@100% 等高分屏与设计稿保持相同页面比例；小于基准时保持 1 倍，继续交给窄窗布局处理。
/// </summary>
public static class UiScalePolicy
{
    public const double DesignWidth = 1280;
    public const double DesignHeight = 720;
    public const double MaxScale = 4;

    public static double Compute(double width, double height)
    {
        if (!(width > 0) || !(height > 0)) return 1;
        var scale = Math.Min(width / DesignWidth, height / DesignHeight);
        return Math.Clamp(scale, 1, MaxScale);
    }
}
