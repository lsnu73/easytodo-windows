using easyTodo.Core.Sync;
using Microsoft.Extensions.DependencyInjection;

namespace easyTodo.SyncServer;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// 注册同步服务器。仅当 options.Role == "host" 时 Kestrel 才真正启动（SyncServerHostedService 内判断）。
    /// </summary>
    public static IServiceCollection AddTodoSyncServer(this IServiceCollection services, Func<IServiceProvider, SyncOptions> optionsFactory)
    {
        services.AddSingleton(optionsFactory);
        services.AddHostedService<SyncServerHostedService>();
        return services;
    }
}
