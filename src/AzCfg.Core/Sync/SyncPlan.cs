using AzCfg.Core.Model;

namespace AzCfg.Core.Sync;

/// <summary>
/// A planned push; <see cref="Warnings"/> carries non-fatal conditions (labels, skipped deletes, ADR 0008).
/// <see cref="LocalOnly"/> lists unmanaged keys of a tracked <c>appsettings*.json</c> values target (ordinal): not pushed unless
/// selected (ADR 0017 D3).
/// </summary>
public sealed record SyncPlan(
    ProjectBinding Binding,
    ConfigEnvironment Environment,
    IReadOnlyList<Change> Changes,
    IReadOnlyList<Conflict> Conflicts,
    bool RequiresVaultChoice,
    bool TouchesGlobal)
{
    public IReadOnlyList<SyncWarning> Warnings { get; init; } = [];

    public IReadOnlyList<string> LocalOnly { get; init; } = [];
}
