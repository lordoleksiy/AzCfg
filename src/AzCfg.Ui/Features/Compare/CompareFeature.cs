using AzCfg.Ui.Application.State;
using AzCfg.Ui.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace AzCfg.Ui.Features.Compare;

public static class CompareFeature
{
    /// <summary>Compare mode of the project tab (§2.6) and the Promote / Transfer command that opens it on two environments.</summary>
    public static IServiceCollection AddCompareFeature(this IServiceCollection services) =>
        services
            .AddScoped<CompareCopier>()
            .AddScoped<PromoteFlow>()
            .AddProjectMode(ProjectMode.Compare, typeof(CompareView))
            .AddCommands<PromoteCommands>();
}
