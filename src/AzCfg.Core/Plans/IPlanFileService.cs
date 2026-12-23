using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;

namespace AzCfg.Core.Plans;

/// <summary>
/// Makes, checks and applies plan files (ADR 0024). Never reads a secret value. Environments are resolved ones
/// (<c>IEnvironmentResolver</c>); one with a <see cref="ConfigEnvironment.Remote"/> is refused with <see cref="InvalidOperationException"/>.
/// </summary>
public interface IPlanFileService
{
    /// <summary>The keys <c>promote</c> takes with <paramref name="options"/>, restricted to <paramref name="keys"/> (<see cref="KeySelector"/> patterns; <c>null</c> = all).</summary>
    Task<PlanFile> CreateTransferAsync(ProjectBinding binding, ConfigEnvironment from, ConfigEnvironment to, PromoteOptions options, IReadOnlyList<string>? keys, CancellationToken ct);

    Task<PlanFile> CreateEditAsync(ProjectBinding binding, ConfigEnvironment env, IReadOnlyList<PlanEdit> edits, CancellationToken ct);

    /// <summary>
    /// Compares every row with Azure now; writes nothing. <paramref name="environments"/> = the person's environments: the target must be one of
    /// them with the same store and label, else <see cref="PlanFileException"/>, as for a file of another service. An input for an unknown row, or
    /// one the row cannot take, throws <see cref="ArgumentException"/> naming the key.
    /// </summary>
    Task<PlanCheck> CheckAsync(ProjectBinding binding, IReadOnlyList<ConfigEnvironment> environments, PlanFile file, IReadOnlyDictionary<ScopedKey, PlanInput>? inputs, CancellationToken ct);

    /// <summary>
    /// Checks the rows <paramref name="selected"/> (<c>null</c> = all) again and, only when each is ready or unchanged, writes them. Missing
    /// confirmations throw <see cref="InvalidOperationException"/> before any write, as <c>ISyncService.ApplyAsync</c> does.
    /// </summary>
    Task<PlanApplyResult> ApplyAsync(
        ProjectBinding binding,
        IReadOnlyList<ConfigEnvironment> environments,
        PlanFile file,
        IReadOnlySet<ScopedKey>? selected,
        IReadOnlyDictionary<ScopedKey, PlanInput>? inputs,
        ApplyOptions options,
        CancellationToken ct);
}
