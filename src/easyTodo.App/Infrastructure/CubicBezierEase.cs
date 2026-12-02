using System.Windows;
using System.Windows.Media.Animation;

namespace easyTodo.App.Infrastructure;

/// <summary>
/// 三次贝塞尔缓动（x 单调，二分求解），对应设计文档 §9.2。
/// EaseInCore 直接求解整条曲线，EasingMode 保持默认 EaseIn；snack 过冲曲线（Y1>1）亦可用。
/// </summary>
public sealed class CubicBezierEase : EasingFunctionBase
{
    public double X1 { get; set; } = 0.65;
    public double Y1 { get; set; } = 0;
    public double X2 { get; set; } = 0.35;
    public double Y2 { get; set; } = 1.00;

    private static double Bez(double t, double a, double b)
    {
        var u = 1 - t;
        return 3 * u * u * t * a + 3 * u * t * t * b + t * t * t;
    }

    protected override double EaseInCore(double t)
    {
        double lo = 0, hi = 1, x = t;
        for (var i = 0; i < 24; i++)
        {
            x = (lo + hi) / 2;
            if (Bez(x, X1, X2) < t) lo = x; else hi = x;
        }
        return Bez(x, Y1, Y2);
    }

    protected override Freezable CreateInstanceCore() => new CubicBezierEase();

    /// <summary>设计文档纸张/详情曲线 cubic-bezier(.22,1,.36,1)。</summary>
    public static CubicBezierEase Paper => new() { X1 = .22, Y1 = 1, X2 = .36, Y2 = 1 };

    /// <summary>撤销纸条过冲曲线 cubic-bezier(.2,1.2,.4,1)。</summary>
    public static CubicBezierEase Snack => new() { X1 = .2, Y1 = 1.2, X2 = .4, Y2 = 1 };

    /// <summary>与 CSS cubic-bezier(x1,y1,x2,y2) 等价：EaseIn 模式直接求解整条曲线，不镜像。</summary>
    public static CubicBezierEase Css(double x1, double y1, double x2, double y2) => new()
    {
        X1 = x1,
        Y1 = y1,
        X2 = x2,
        Y2 = y2,
        EasingMode = EasingMode.EaseIn,
    };
}
