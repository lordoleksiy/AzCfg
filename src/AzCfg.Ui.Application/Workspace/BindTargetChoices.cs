using AzCfg.Core.Conventions;
using AzCfg.Core.UseCases;

namespace AzCfg.Ui.Application.Workspace;

/// <summary>
/// The options of the bind wizard (ADR 0017 D1, D7): <see cref="Values"/> may include the tracked <c>appsettings.json</c>
/// (values only); <see cref="Secrets"/> never does. <see cref="Recommendation"/> is the project kind's convention (<c>null</c> for a
/// library); its targets are preselected when the project is not bound yet.
/// </summary>
public sealed record BindTargetChoices(
    IReadOnlyList<LocalTargetOption> Values,
    IReadOnlyList<LocalTargetOption> Secrets,
    TargetRecommendation? Recommendation);
