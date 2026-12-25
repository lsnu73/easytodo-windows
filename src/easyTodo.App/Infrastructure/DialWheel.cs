namespace easyTodo.App.Infrastructure;

/// <summary>纸面表盘滚轮步进（纯函数）：正滚加一、负滚减一，并在 0..total-1 内回绕。</summary>
public static class DialWheel
{
    public static int NextValue(int value, int total, int wheelDelta)
    {
        if (total <= 0 || wheelDelta == 0) return value;
        var step = wheelDelta > 0 ? 1 : -1;
        return ((value + step) % total + total) % total;
    }
}
