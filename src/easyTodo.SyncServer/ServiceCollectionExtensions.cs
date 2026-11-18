using easyTodo.Core.Abstractions;
using easyTodo.Core.Sync;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace easyTodo.SyncServer;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// 注册同步服务器。仅当 options.Role == "host" 时 Kestrel 才真正启动（SyncServerHostedService 内判断）。
    /// 注意：不在此注册 SyncOptions（由 App 统一注册一次），扩展只消费工厂——避免自引用注册导致 DI 无限递归。
    /// </summary>
    public static IServiceCollection AddTodoSyncServer(this IServiceCollection services, Func<IServiceProvider, SyncOptions> optionsFactory)
    {
        services.AddHostedService(sp => new SyncServerHostedService(
            optionsFactory(sp),
            sp.GetRequiredService<ITodoStore>(),
            sp.GetRequiredService<IHostApplicationLifetime>()));
        return services;
    }
}
