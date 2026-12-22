using AzCfg.Core.Abstractions;
using AzCfg.Core.Mapping;
using AzCfg.Core.Migration;
using AzCfg.Core.Model;
using AzCfg.Core.Remotes;
using AzCfg.Core.Sync;

namespace AzCfg.Core.UseCases;

/// <summary>
/// Reads App Settings and App Configuration and classifies them with <see cref="MigrationPlanner"/> (ADR 0014, amendment 2).
/// Platform keys are never read (provider); <see cref="RemoteBinding.Keep"/> keys are read and classified as Keep. Values never leave
/// <see cref="ConfigValue"/>; the plan of <see cref="PlanRemoveMigratedAsync"/> deletes only keys that already exist unchanged in App Configuration.
/// </summary>
public sealed class MigrationService(IConfigStore store, IEnumerable<IRemoteConfigProvider> providers) : IMigrationService
{
    private readonly IReadOnlyList<IRemoteConfigProvider> _providers = [.. providers];

    public async Task<MigrationProposal> ProposeAsync(IReadOnlyList<ProjectBinding> bindings, ConfigEnvironment env, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        ArgumentNullException.ThrowIfNull(env);
        List<MigrationApp> apps = [];
        Dictionary<string, IReadOnlyList<ConfigEntry>> appConfiguration = new(StringComparer.Ordinal);
        foreach (var binding in bindings)
        {
            foreach (var remote in binding.Remotes ?? [])
            {
                if (LocationFor(remote, env.Name) is not { } location)
                {
                    continue;
                }

                var settings = await ProviderFor(location).ReadAsync(location, binding.Service, ct).ToListAsync(ct);
                apps.Add(new(remote.Name, binding.Service, settings, remote.Keep));
                if (!appConfiguration.ContainsKey(binding.Service))
                {
                    appConfiguration[binding.Service] = LabelSelector.Select(await store.ReadAsync(env, binding.Service, ct).ToListAsync(ct), env).Entries;
                }
            }
        }

        return MigrationPlanner.Plan(new(env.Name, apps, appConfiguration, [.. _providers.SelectMany(p => p.PlatformIgnore).Distinct(StringComparer.OrdinalIgnoreCase)]));
    }

    public async Task<SyncPlan> PlanCopyAsync(ProjectBinding binding, ConfigEnvironment appEnv, ConfigEnvironment appConfigurationEnv, IReadOnlyCollection<string> keyPatterns, bool global, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(appEnv);
        ArgumentNullException.ThrowIfNull(appConfigurationEnv);
        ArgumentNullException.ThrowIfNull(keyPatterns);
        if (appEnv.Remote is not { } remote || appConfigurationEnv.Remote is not null)
        {
            throw new ArgumentException("Migration copies from an app (env@remote) into App Configuration (env).", nameof(appEnv));
        }

        var scope = global ? ConfigScope.Global : ConfigScope.Service;
        var existing = LabelSelector.Select(await store.ReadAsync(appConfigurationEnv, binding.Service, ct).ToListAsync(ct), appConfigurationEnv).Entries
            .Where(e => e.Scope == scope).Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
        IReadOnlyList<string> patterns = [.. keyPatterns];
        var settings = await ProviderFor(remote.Location).ReadAsync(remote.Location, binding.Service, remote.Keep, ct).ToListAsync(ct);
        List<Change> changes =
        [
            .. settings
                .Where(e => !existing.Contains(e.Key) && KeySelector.IsSelected(patterns, e.Key, ConfigScope.Service))
                .OrderBy(e => e.Key, StringComparer.Ordinal)
                .Select(e => Copy(new ConfigEntry(e.Key, scope, e.Value, Label: appConfigurationEnv.WriteLabel))),
        ];
        return new SyncPlan(binding, appConfigurationEnv, changes, [], false, global && changes.Count > 0);
    }

    /// <summary>An <c>Add</c> of the setting; a Key Vault reference names its vault and secret as a link to an existing secret (ADR 0018 amendment 2, B1).</summary>
    private static Change Copy(ConfigEntry entry) => entry.Value is ConfigValue.KeyVaultRef reference
        ? new(ChangeKind.Add, null, entry, KeyMapper.SecretNameOf(reference.SecretUri)) { SecretAction = SecretAction.LinkExisting, Vault = reference.SecretUri.Host }
        : new(ChangeKind.Add, null, entry);

    public async Task<SyncPlan> PlanRemoveMigratedAsync(ProjectBinding binding, ConfigEnvironment appEnv, ConfigEnvironment appConfigurationEnv, IReadOnlyCollection<string>? keyPatterns, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(appEnv);
        ArgumentNullException.ThrowIfNull(appConfigurationEnv);
        var remote = appEnv.Remote ?? throw new ArgumentException("The environment has no remote to remove settings from.", nameof(appEnv));
        var only = new RemoteBinding(remote.Name, remote.Location.Kind, new Dictionary<string, RemoteLocation> { [appConfigurationEnv.Name] = remote.Location }, remote.Keep);
        var proposal = await ProposeAsync([binding with { Remotes = [only] }], appConfigurationEnv, ct);
        IReadOnlyList<string>? patterns = keyPatterns is { Count: > 0 } ? [.. keyPatterns] : null;

        List<Change> changes =
        [
            .. proposal.Items
                .Where(i => i.Classification == MigrationClassification.AlreadyThere && KeySelector.IsSelected(patterns, i.Key, ConfigScope.Service))
                .Select(i => new Change(ChangeKind.Delete, new ConfigEntry(i.Key, ConfigScope.Service, i.Value), null)),
        ];
        List<SyncWarning> warnings = changes.Count == 0
            ? []
            : [new(SyncWarningKind.RestartsApp, "", $"Applying this plan changes the App Settings of '{remote.Name}', which restarts the app.")];
        return new SyncPlan(binding, appEnv, changes, [], false, false) { Warnings = warnings };
    }

    private static RemoteLocation? LocationFor(RemoteBinding remote, string environment) =>
        remote.LocationByEnvironment.FirstOrDefault(p => string.Equals(p.Key, environment, StringComparison.OrdinalIgnoreCase)).Value;

    private IRemoteConfigProvider ProviderFor(RemoteLocation location) =>
        _providers.FirstOrDefault(p => p.Kind == location.Kind)
        ?? throw new InvalidOperationException($"No provider is registered for remote kind {location.Kind}.");
}
