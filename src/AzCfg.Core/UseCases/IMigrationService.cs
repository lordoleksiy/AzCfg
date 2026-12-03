using AzCfg.Core.Migration;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;

namespace AzCfg.Core.UseCases;

/// <summary>Migration of App Service / Function App settings into App Configuration (ADR 0014, amendment 2).</summary>
public interface IMigrationService
{
    /// <summary>
    /// Reads the App Settings of every remote of <paramref name="bindings"/> for <paramref name="env"/> (App Configuration side,
    /// <see cref="ConfigEnvironment.Remote"/> is <c>null</c>) and the App Configuration entries of their services, then classifies
    /// them with <c>MigrationPlanner</c>. The CLI passes the current project's binding; the UI passes the workspace's bindings.
    /// </summary>
    Task<MigrationProposal> ProposeAsync(IReadOnlyList<ProjectBinding> bindings, ConfigEnvironment env, CancellationToken ct);

    /// <summary>
    /// Step 2: a plan deleting from <paramref name="appEnv"/> (an environment with a remote) the keys whose App Configuration value in
    /// <paramref name="appConfigurationEnv"/> is the same (<see cref="MigrationClassification.AlreadyThere"/>), limited to
    /// <paramref name="keyPatterns"/> when given. The plan carries <see cref="SyncWarningKind.RestartsApp"/>; apply it with
    /// <see cref="ISyncService.ApplyAsync"/>.
    /// </summary>
    /// <summary>
    /// Step 1 (ADR 0014, amendment 3): a plan adding to <paramref name="appConfigurationEnv"/> (no remote) the app settings of
    /// <paramref name="appEnv"/> (with a remote) whose key matches <paramref name="keyPatterns"/> and that App Configuration does not hold yet at
    /// the target scope (service, or <c>global:</c> when <paramref name="global"/>). Plain values are copied as they are and a Key Vault
    /// reference as the <b>same</b> reference (no secret value is read or created). Platform keys and the remote's Keep patterns are never
    /// copied. New entries get <see cref="ConfigEnvironment.WriteLabel"/>. Apply it with <see cref="ISyncService.ApplyAsync"/>.
    /// Throws <see cref="ArgumentException"/> when <paramref name="appEnv"/> has no remote or <paramref name="appConfigurationEnv"/> has one.
    /// </summary>
    Task<SyncPlan> PlanCopyAsync(ProjectBinding binding, ConfigEnvironment appEnv, ConfigEnvironment appConfigurationEnv, IReadOnlyCollection<string> keyPatterns, bool global, CancellationToken ct);

    Task<SyncPlan> PlanRemoveMigratedAsync(ProjectBinding binding, ConfigEnvironment appEnv, ConfigEnvironment appConfigurationEnv, IReadOnlyCollection<string>? keyPatterns, CancellationToken ct);
}
