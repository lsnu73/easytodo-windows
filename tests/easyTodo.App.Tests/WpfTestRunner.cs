using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using easyTodo.App;

namespace easyTodo.App.Tests;

public static class WpfTestRunner
{
    private static readonly object Gate = new();
    private static Dispatcher? _dispatcher;

    public static void Run(Action action)
    {
        EnsureDispatcher();
        Exception? failure = null;
        _dispatcher!.Invoke(() =>
        {
            try { action(); }
            catch (Exception ex) { failure = ex; }
        });
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static void EnsureDispatcher()
    {
        lock (Gate)
        {
            if (_dispatcher is not null) return;
            using var ready = new ManualResetEventSlim();
            var thread = new Thread(() =>
            {
                var app = new App();
                app.InitializeComponent();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                _dispatcher = Dispatcher.CurrentDispatcher;
                ready.Set();
                Dispatcher.Run();
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            ready.Wait();
        }
    }
}
