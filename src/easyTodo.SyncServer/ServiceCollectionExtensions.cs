using easyTodo.Core.Sync;
using Microsoft.Extensions.DependencyInjection;

namespace easyTodo.SyncServer;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// 注册同步服务器（骨架占位）。仅主机角色时启动 Kestrel 的角色判断在第 12 章接入。
    /// </summary>
    public static IServiceCollection AddTodoSyncServer(this IServiceCollection services, SyncOptions options)
    {
        services.AddSingleton(options);
        services.AddHostedService<SyncServerHostedService>();
        return services;
    }
}
