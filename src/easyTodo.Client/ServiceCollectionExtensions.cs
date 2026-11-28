using easyTodo.Core.Sync;
using Microsoft.Extensions.DependencyInjection;

namespace easyTodo.Client;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// 注册同步客户端：心跳 / 对账 / notify 监听（开发文档 12.6）。
    /// 注意：不在此注册 SyncOptions（由 App 统一注册一次），扩展只消费工厂。
    /// </summary>
    public static IServiceCollection AddTodoSyncClient(this IServiceCollection services, Func<IServiceProvider, SyncOptions> optionsFactory)
    {
        services.AddHostedService(sp => new SyncClientHostedService(optionsFactory(sp), sp.GetService<TimeProvider>()));
        return services;
    }
}
