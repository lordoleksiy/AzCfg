using AzCfg.Core.Model;
using AzCfg.Ui.Application.Sync;

namespace AzCfg.Ui.Application.Remotes;

/// <summary>
/// Migration of App Settings into App Configuration for the UI (ADR 0014 amendment 2 rule 7, amendment 3). Both steps return a
/// <see cref="PushPreview"/> (<see cref="PushOrigin.Migration"/>) applied with <see cref="ISyncWorkflowService.ApplyAsync"/> and its
/// usual guards (protected → typed name, global → confirmation).
/// </summary>
public interface IMigrationWorkflowService
{
    /// <summary><c>IMigrationService.ProposeAsync</c> over the workspace's bindings for <paramref name="env"/> (no remote), as rows.</summary>
    Task<MigrationView> LoadAsync(IReadOnlyList<ProjectBinding> bindings, ConfigEnvironment env, CancellationToken ct);

    /// <summary>
    /// Step 1: copy <paramref name="keys"/> of the app (<paramref name="appEnv"/>, with a remote) into App Configuration
    /// (<paramref name="target"/>, without one) — <c>IMigrationService.PlanCopyAsync</c>: plain values as they are, Key Vault references as
    /// the same reference; <paramref name="keys"/> are key patterns; <paramref name="global"/> puts them in <c>global:</c>.
    /// Throws <see cref="ArgumentException"/> when <paramref name="appEnv"/> has no remote or <paramref name="target"/> has one.
    /// </summary>
    Task<PushPreview> PreviewCopyAsync(ProjectBinding binding, ConfigEnvironment appEnv, ConfigEnvironment target, IReadOnlyCollection<string> keys, bool global, CancellationToken ct);

    /// <summary>
    /// Step 2: <c>IMigrationService.PlanRemoveMigratedAsync</c> — deletes from the app only keys App Configuration already holds with the
    /// same value, limited to <paramref name="keyPatterns"/> when given; the plan carries the <c>RestartsApp</c> warning.
    /// </summary>
    Task<PushPreview> PreviewRemoveAsync(ProjectBinding binding, ConfigEnvironment appEnv, ConfigEnvironment target, IReadOnlyCollection<string>? keyPatterns, CancellationToken ct);
}
