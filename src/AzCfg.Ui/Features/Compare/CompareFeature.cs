using AzCfg.Ui.Application.PlanReview;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Shared;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AzCfg.Ui.Features.Compare;

public static class CompareFeature
{
    /// <summary>
    /// Compare mode of the project tab (§2.6) and the Promote / Transfer command that opens it on two environments. <i>Prepare
    /// transfer</i> opens the Review plan tab through <see cref="IPlanReviewOpener"/>.
    /// </summary>
    public static IServiceCollection AddCompareFeature(this IServiceCollection services)
    {
        services.TryAddScoped<IPlanReviewOpener, NoOpPlanReviewOpener>();
        return services
            .AddScoped<CompareCopier>()
            .AddScoped<PromoteFlow>()
            .AddProjectMode(ProjectMode.Compare, typeof(CompareView))
            .AddCommands<PromoteCommands>();
    }
}
