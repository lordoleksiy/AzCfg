using AzCfg.Ui.Application.State;
using AzCfg.Ui.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace AzCfg.Ui.Features.PlanReview;

public static class PlanReviewFeature
{
    /// <summary>The Review plan tab (ADR 0024 D7): a plan file of <c>azcfg ui --review FILE</c> or a transfer prepared in Compare.</summary>
    public static IServiceCollection AddPlanReviewFeature(this IServiceCollection services) =>
        services.AddTab(TabKind.PlanReview, typeof(PlanReviewTab));
}
