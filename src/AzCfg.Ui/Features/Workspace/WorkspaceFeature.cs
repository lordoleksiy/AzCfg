using AzCfg.Ui.Application.Launch;
using AzCfg.Ui.Application.PlanReview;
using AzCfg.Ui.Application.Workspace;
using AzCfg.Ui.Shared;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AzCfg.Ui.Features.Workspace;

public static class WorkspaceFeature
{
    /// <summary>
    /// The WORKSPACE sidebar section, Open folder, the bind wizard (<see cref="IBindingFlow"/>), the workspace commands, and the
    /// launch requests / project auto-open of <c>azcfg ui [PATH]</c> (1.4.1).
    /// </summary>
    public static IServiceCollection AddWorkspaceFeature(this IServiceCollection services)
    {
        services.TryAddSingleton<LaunchRequests>();
        services.TryAddSingleton<ProjectAutoOpen>();
        services.TryAddScoped<IPlanReviewOpener, NoOpPlanReviewOpener>();
        return services
            .AddScoped<WorkspaceActions>()
            .AddScoped<IBindingFlow, BindingFlow>()
            .AddSidebarSection("workspace", "Workspace", typeof(WorkspaceSection), 10)
            .AddCommands<WorkspaceCommands>();
    }
}
