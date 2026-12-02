using AzCfg.Core.Conventions;
using AzCfg.Core.Model;
using AzCfg.Core.UseCases;

namespace AzCfg.Ui.Application.Workspace;

/// <summary>Builds the bind wizard's target lists and preselection from a setup proposal (ADR 0017 D1, D7).</summary>
public static class BindTargets
{
    /// <summary>
    /// Values: the proposal's options (deduplicated) plus <c>appsettings.json</c> for an application that is not a Function App,
    /// when no option offers it yet (<paramref name="appSettingsExists"/> says whether the file is there), plus the current values
    /// target of a re-bind when it is not offered. Secrets: every option
    /// except an <see cref="LocalTargetKind.AppSettings"/> one — a tracked file is never a secrets target.
    /// </summary>
    public static BindTargetChoices From(ProjectSetupProposal proposal, bool appSettingsExists)
    {
        ArgumentNullException.ThrowIfNull(proposal);

        var options = proposal.Resolution.TargetOptions.DistinctBy(o => o.Target).ToList();
        var project = proposal.Project;
        var values = new List<LocalTargetOption>(options);
        if (!project.IsLibrary && project.Kind != ProjectKind.Functions && !values.Any(o => o.Target.Kind == LocalTargetKind.AppSettings))
        {
            var appSettings = new LocalTargetBinding(LocalTargetKind.AppSettings, project.CsprojPath, LocalFileFormat.NestedJson);
            values.Add(new LocalTargetOption(appSettings, appSettingsExists, IsSafeForSecrets: false));
        }

        // A re-bind keeps showing the current values file even when no target offers it (e.g. appsettings.Development.json).
        if (proposal.Resolution.Existing?.ValuesTarget is { } current && !values.Any(o => o.Target == current))
        {
            values.Add(new LocalTargetOption(current, Exists: true, IsSafeForSecrets: false));
        }

        IReadOnlyList<LocalTargetOption> secrets = [.. options.Where(o => o.Target.Kind != LocalTargetKind.AppSettings)];
        return new BindTargetChoices(values, secrets, TargetConventions.Recommend(project));
    }

    /// <summary>
    /// The preselected values and secrets targets: the existing binding's, else the recommended ones when offered (secrets only
    /// when safe), else the first option (the first safe one for secrets).
    /// </summary>
    public static (LocalTargetBinding? Values, LocalTargetBinding? Secrets) Preselect(BindTargetChoices choices, ProjectBinding? existing)
    {
        ArgumentNullException.ThrowIfNull(choices);

        if (existing is not null)
        {
            return (existing.ValuesTarget, existing.SecretsTarget);
        }

        var recommendation = choices.Recommendation;
        var values = choices.Values.FirstOrDefault(o => IsRecommended(o.Target, recommendation?.Values))?.Target
            ?? choices.Values.FirstOrDefault()?.Target;
        var secrets = choices.Secrets.FirstOrDefault(o => o.IsSafeForSecrets && IsRecommended(o.Target, recommendation?.Secrets))?.Target
            ?? choices.Secrets.FirstOrDefault(o => o.IsSafeForSecrets)?.Target;
        return (values, secrets);
    }

    /// <summary><c>true</c> when <paramref name="target"/> is the recommended target (same kind and file).</summary>
    public static bool IsRecommended(LocalTargetBinding target, LocalTargetBinding? recommended) =>
        recommended is not null && target.Kind == recommended.Kind && target.ResolvedFileName.Equals(recommended.ResolvedFileName, StringComparison.OrdinalIgnoreCase);
}
