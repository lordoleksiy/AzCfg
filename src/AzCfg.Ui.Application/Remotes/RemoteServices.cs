using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AzCfg.Ui.Application.Remotes;

public static class RemoteServices
{
    public static IServiceCollection AddRemoteServices(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        return services
            .AddSingleton<IRemoteService, RemoteService>()
            .AddSingleton<IMigrationWorkflowService, MigrationWorkflowService>();
    }
}
