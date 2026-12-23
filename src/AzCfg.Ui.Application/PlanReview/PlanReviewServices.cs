using AzCfg.Core.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace AzCfg.Ui.Application.PlanReview;

public static class PlanReviewServices
{
    /// <summary>The plan file loader (singleton) and the per-circuit Review plan state.</summary>
    public static IServiceCollection AddPlanReviewServices(this IServiceCollection services) => services
        .AddSingleton<IPlanFileLoader>(sp => PlanFileLoader.Create(sp.GetRequiredService<IUserStateStore>()))
        .AddScoped<PlanReviews>()
        .AddScoped<PlanReviewService>()
        .AddScoped<IPlanReviewOpener>(sp => sp.GetRequiredService<PlanReviewService>());
}
