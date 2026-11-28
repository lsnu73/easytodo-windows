using System.Windows.Threading;

namespace easyTodo.App.Infrastructure;

internal sealed class PaperShadowUpdater
{
    private static readonly TimeSpan ResizeDebounce = TimeSpan.FromMilliseconds(120);
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = ResizeDebounce };
    private Action? _pending;

    public PaperShadowUpdater()
    {
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            var update = _pending;
            _pending = null;
            update?.Invoke();
        };
    }

    public void Update(Action refresh, bool defer = false)
    {
        if (!defer)
        {
            _timer.Stop();
            _pending = null;
            refresh();
            return;
        }

        // 缩放时让旧位图随纸面拉伸，停止缩放后再按最终尺寸重新烘焙。
        _pending = refresh;
        _timer.Stop();
        _timer.Start();
    }
}
