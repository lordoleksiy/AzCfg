using AzCfg.Core.Migration;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Remotes;
using AzCfg.Ui.Application.Sync;

namespace AzCfg.Ui.Tests.Features.Sync.Fakes;

/// <summary>A configurable <see cref="MigrationView"/>; the copy and remove previews are plans of Add / Delete changes of the asked keys.</summary>
internal sealed class FakeMigrationWorkflowService : IMigrationWorkflowService
{
    public IReadOnlyList<MigrationRow> Rows { get; set; } = [];

    public IReadOnlyList<string> Hints { get; set; } = ["Platform keys stay in App Settings."];

    /// <summary>Appended to every copy plan (a secret change in the plan must never reach the markup).</summary>
    public IReadOnlyList<Change> ExtraChanges { get; set; } = [];

    public List<IReadOnlyList<ProjectBinding>> Loaded { get; } = [];

    public List<(ConfigEnvironment AppEnv, ConfigEnvironment Target, IReadOnlyList<string> Keys, bool Global)> Copies { get; } = [];

    public List<(ConfigEnvironment AppEnv, ConfigEnvironment Target, IReadOnlyCollection<string>? Keys)> Removals { get; } = [];

    public Task<MigrationView> LoadAsync(IReadOnlyList<ProjectBinding> bindings, ConfigEnvironment env, CancellationToken ct)
    {
        Loaded.Add(bindings);
        return Task.FromResult(new MigrationView(env, Rows, Hints, DateTimeOffset.UnixEpoch));
    }

    public Task<PushPreview> PreviewCopyAsync(ProjectBinding binding, ConfigEnvironment appEnv, ConfigEnvironment target, IReadOnlyCollection<string> keys, bool global, CancellationToken ct)
    {
        Copies.Add((appEnv, target, [.. keys], global));
        var scope = global ? ConfigScope.Global : ConfigScope.Service;
        var plan = new SyncPlan(binding, target, [.. keys.Select(k => SyncFixtures.Add(k, "v", scope)), .. ExtraChanges], [], false, global);
        return Task.FromResult(PlanRows.Preview(plan, PushOrigin.Migration));
    }

    public Task<PushPreview> PreviewRemoveAsync(ProjectBinding binding, ConfigEnvironment appEnv, ConfigEnvironment target, IReadOnlyCollection<string>? keyPatterns, CancellationToken ct)
    {
        Removals.Add((appEnv, target, keyPatterns));
        var deletes = Rows.Where(r => r.Classification == MigrationClassification.AlreadyThere)
            .Select(r => new Change(ChangeKind.Delete, SyncFixtures.Entry(r.Key, "v"), null)).ToList();
        var plan = new SyncPlan(binding, appEnv, deletes, [], false, false);
        return Task.FromResult(PlanRows.Preview(plan, PushOrigin.Migration));
    }
}
