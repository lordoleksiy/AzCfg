using AzCfg.Core.Layers;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Features.Project;
using AzCfg.Ui.Shared;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AzCfg.Ui.Features.Browse;

public static class BrowseFeature
{
    /// <summary>
    /// Browse mode of the project tab (§2.5), its editor (drafts, local writes) and the <c>browse.*</c> commands. The layers service
    /// (ADR 0017 D6) comes from <c>AddAzCfg</c>; Core's placeholder is the fallback when the host registered none.
    /// </summary>
    public static IServiceCollection AddBrowseFeature(this IServiceCollection services)
    {
        services.TryAddSingleton<IConfigLayersService, ConfigLayersService>();
        services.TryAddScoped<ProjectCommandTargets>();
        services.TryAddScoped<ActiveProjectSession>();
        services.TryAddSingleton<IFileOpener, ProcessFileOpener>();
        return services
            .AddScoped<BrowseEditor>()
            .AddProjectMode(ProjectMode.Browse, typeof(BrowseView))
            .AddCommands<BrowseCommands>();
    }
}
