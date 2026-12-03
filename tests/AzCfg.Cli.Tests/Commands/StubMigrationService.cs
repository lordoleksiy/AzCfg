using AzCfg.Core.Migration;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Core.UseCases;

namespace AzCfg.Cli.Tests.Commands;

/// <summary><see cref="IMigrationService"/> for tests that only need the command to be constructible.</summary>
internal sealed class StubMigrationService : IMigrationService
{
    public Task<MigrationProposal> ProposeAsync(IReadOnlyList<ProjectBinding> bindings, ConfigEnvironment env, CancellationToken ct) => throw new NotSupportedException();

    public Task<SyncPlan> PlanCopyAsync(ProjectBinding binding, ConfigEnvironment appEnv, ConfigEnvironment appConfigurationEnv, IReadOnlyCollection<string> keyPatterns, bool global, CancellationToken ct) => throw new NotSupportedException();

    public Task<SyncPlan> PlanRemoveMigratedAsync(ProjectBinding binding, ConfigEnvironment appEnv, ConfigEnvironment appConfigurationEnv, IReadOnlyCollection<string>? keyPatterns, CancellationToken ct) => throw new NotSupportedException();
}
