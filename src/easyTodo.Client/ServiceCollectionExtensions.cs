using easyTodo.Core.Sync;
using Microsoft.Extensions.DependencyInjection;

namespace easyTodo.Client;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// 注册同步客户端（骨架占位）：心跳 / 对账 / notify 监听在第 12 章接入。
    /// </summary>
    public static IServiceCollection AddTodoSyncClient(this IServiceCollection services, Func<IServiceProvider, SyncOptions> optionsFactory)
    {
        services.AddSingleton(optionsFactory);
        services.AddHostedService<SyncClientHostedService>();
        return services;
    }
}
