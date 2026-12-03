using AzCfg.Core.Mapping;
using AzCfg.Core.Migration;
using AzCfg.Core.Model;
using AzCfg.Core.UseCases;
using AzCfg.Ui.Application.Sync;

namespace AzCfg.Ui.Application.Remotes;

/// <summary>Adapter over <see cref="IMigrationService"/>; rows hold plain values and secret names only.</summary>
public sealed class MigrationWorkflowService(IMigrationService migration, TimeProvider time) : IMigrationWorkflowService
{
    public async Task<MigrationView> LoadAsync(IReadOnlyList<ProjectBinding> bindings, ConfigEnvironment env, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(env);
        var proposal = await migration.ProposeAsync(bindings, env with { Remote = null }, ct);
        return new(env, [.. proposal.Items.Select(Row)], proposal.Hints, time.GetUtcNow());
    }

    public async Task<PushPreview> PreviewCopyAsync(ProjectBinding binding, ConfigEnvironment appEnv, ConfigEnvironment target, IReadOnlyCollection<string> keys, bool global, CancellationToken ct)
    {
        EnsureDirection(appEnv, target);
        ArgumentNullException.ThrowIfNull(keys);
        return PlanRows.Preview(await migration.PlanCopyAsync(binding, appEnv, target, keys, global, ct), PushOrigin.Migration);
    }

    public async Task<PushPreview> PreviewRemoveAsync(ProjectBinding binding, ConfigEnvironment appEnv, ConfigEnvironment target, IReadOnlyCollection<string>? keyPatterns, CancellationToken ct)
    {
        EnsureDirection(appEnv, target);
        return PlanRows.Preview(await migration.PlanRemoveMigratedAsync(binding, appEnv, target, keyPatterns, ct), PushOrigin.Migration);
    }

    private static void EnsureDirection(ConfigEnvironment appEnv, ConfigEnvironment target)
    {
        ArgumentNullException.ThrowIfNull(appEnv);
        ArgumentNullException.ThrowIfNull(target);
        if (appEnv.Remote is null || target.Remote is not null)
        {
            throw new ArgumentException("Migration goes from an app (env@remote) into App Configuration (env).", nameof(appEnv));
        }
    }

    private static MigrationRow Row(MigrationItem item) => new(
        item.Remote,
        item.Service,
        item.Key,
        item.Classification,
        item.Reason,
        Plain(item.Value),
        SecretName(item.Value),
        item.AppConfigurationValue is { } ac ? Plain(ac) : null,
        item.AppConfigurationValue is { } acs ? SecretName(acs) : null);

    private static string? Plain(ConfigValue value) => value is ConfigValue.Plain plain ? plain.Value : null;

    private static string? SecretName(ConfigValue value) => value switch
    {
        ConfigValue.KeyVaultRef r => KeyMapper.SecretNameOf(r.SecretUri),
        ConfigValue.ResolvedSecret r => KeyMapper.SecretNameOf(r.SecretUri),
        _ => null,
    };
}
