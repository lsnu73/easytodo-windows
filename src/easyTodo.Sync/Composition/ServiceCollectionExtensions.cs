using easyTodo.Sync.Client;
using easyTodo.Sync.Contracts;
using easyTodo.Sync.Discovery;
using easyTodo.Sync.Server;
using Microsoft.Extensions.DependencyInjection;

namespace easyTodo.Sync.Composition;

/// <summary>同步模块装配（开发文档 §13.1）：主机、客户端与发现层按角色启动，App 只注入 SyncOptions。</summary>
public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddEasyTodoSync(
        this IServiceCollection services, Func<IServiceProvider, SyncOptions> optionsFactory)
    {
        services.AddSingleton(optionsFactory);
        services.AddSingleton<SyncServerHostedService>();
        services.AddSingleton<SyncClientHostedService>();
        services.AddSingleton<SyncDiscoveryService>();
        services.AddHostedService(provider => provider.GetRequiredService<SyncServerHostedService>());
        services.AddHostedService(provider => provider.GetRequiredService<SyncClientHostedService>());
        services.AddHostedService(provider => provider.GetRequiredService<SyncDiscoveryService>());
        return services;
    }
}