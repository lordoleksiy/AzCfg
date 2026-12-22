using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Sync;

namespace AzCfg.Ui.Tests.Features.Sync.Fakes;

/// <summary>Previews from configurable plans; Select/Check delegate to the real service (pure Core rules); writes are recorded.</summary>
internal sealed class FakeSyncWorkflowService : ISyncWorkflowService
{
    private readonly SyncWorkflowService _rules = new(null!, null!, null!);

    public Func<ProjectBinding, ConfigEnvironment, SyncPlan> PushPlan { get; set; } = (b, e) => SyncFixtures.Plan(b, e);

    public Func<RemoteDraft, SyncPlan>? DraftPlan { get; set; }

    public PullPreview? PullPreview { get; set; }

    public ApplyResult ApplyResult { get; set; } = new(1, []);

    public TaskCompletionSource? ApplyGate { get; set; }

    /// <summary>Non-empty: a pull without <see cref="PullOptions.ConfirmUnmanaged"/> is blocked with <see cref="PullBlockReason.UnmanagedLocalKeys"/> naming these keys (nothing is recorded).</summary>
    public IReadOnlyList<string> Unmanaged { get; set; } = [];

    public Queue<PullResult> PullResults { get; } = new();

    public IReadOnlyList<AzureResource> Vaults { get; set; } = [];

    public List<ProjectBinding> PushPreviews { get; } = [];

    public List<IReadOnlySet<string>> Selections { get; } = [];

    public List<(PushPreview Preview, ApplyConfirmation Confirmation)> Applied { get; } = [];

    public List<(string Key, ConflictChoice Choice)> Resolved { get; } = [];

    public List<(ConfigEnvironment Env, bool Force)> Pulls { get; } = [];

    public List<IReadOnlyCollection<string>> PulledSelected { get; } = [];

    public Task<PushPreview> PreviewPushAsync(ProjectBinding binding, ConfigEnvironment env, bool includeDeletes, CancellationToken ct) =>
        PreviewPushAsync(binding, env, includeDeletes, [], ct);

    /// <summary>The checked local-only keys of every push preview, in order.</summary>
    public List<IReadOnlyList<string>> IncludedLocalOnly { get; } = [];

    /// <summary>When set, the plan for the checked local-only keys (ADR 0017 D3); else <see cref="PushPlan"/>.</summary>
    public Func<ProjectBinding, ConfigEnvironment, IReadOnlyList<string>, SyncPlan>? LocalOnlyPlan { get; set; }

    public Task<PushPreview> PreviewPushAsync(ProjectBinding binding, ConfigEnvironment env, bool includeDeletes, IReadOnlyList<string> includeLocalOnly, CancellationToken ct) =>
        PreviewPushAsync(binding, env, includeDeletes, includeLocalOnly, [], ct);

    /// <summary>The global-delete keys of every push preview, in order.</summary>
    public List<IReadOnlyList<string>> DeletedGlobal { get; } = [];

    /// <summary>When set, the plan for the checked global deletes (ADR 0018 D3); else <see cref="PushPlan"/>.</summary>
    public Func<ProjectBinding, ConfigEnvironment, IReadOnlyList<string>, SyncPlan>? GlobalDeletePlan { get; set; }

    public Task<PushPreview> PreviewPushAsync(ProjectBinding binding, ConfigEnvironment env, bool includeDeletes, IReadOnlyList<string> includeLocalOnly, IReadOnlyList<string> deleteGlobal, CancellationToken ct) =>
        PreviewPushAsync(binding, env, includeDeletes, includeLocalOnly, deleteGlobal, [], ct);

    /// <summary>The keep-plain keys of every push preview, in order.</summary>
    public List<IReadOnlyList<string>> KeptPlain { get; } = [];

    /// <summary>When set, the plan for the keep-plain keys (ADR 0018 amendment 1); else <see cref="PushPlan"/>.</summary>
    public Func<ProjectBinding, ConfigEnvironment, IReadOnlyList<string>, SyncPlan>? KeepPlainPlan { get; set; }

    public Task<PushPreview> PreviewPushAsync(ProjectBinding binding, ConfigEnvironment env, bool includeDeletes, IReadOnlyList<string> includeLocalOnly, IReadOnlyList<string> deleteGlobal, IReadOnlyList<string> keepPlain, CancellationToken ct) =>
        PreviewPushAsync(binding, env, includeDeletes, includeLocalOnly, deleteGlobal, keepPlain, [], ct);

    /// <summary>The secret choices of every push preview, in order.</summary>
    public List<IReadOnlyList<SecretChoice>> SecretChoices { get; } = [];

    /// <summary>When set, the plan for the secret choices (ADR 0018 amendment 2, B3); else <see cref="PushPlan"/>.</summary>
    public Func<ProjectBinding, ConfigEnvironment, IReadOnlyList<SecretChoice>, SyncPlan>? SecretChoicePlan { get; set; }

    public Task<PushPreview> PreviewPushAsync(ProjectBinding binding, ConfigEnvironment env, bool includeDeletes, IReadOnlyList<string> includeLocalOnly, IReadOnlyList<string> deleteGlobal, IReadOnlyList<string> keepPlain, IReadOnlyList<SecretChoice> secretChoices, CancellationToken ct)
    {
        SecretChoices.Add(secretChoices);
        KeptPlain.Add(keepPlain);
        DeletedGlobal.Add(deleteGlobal);
        PushPreviews.Add(binding);
        IncludedLocalOnly.Add(includeLocalOnly);
        var plan = SecretChoicePlan is { } choicePlan ? choicePlan(binding, env, secretChoices) : KeepPlainPlan is { } plainPlan ? plainPlan(binding, env, keepPlain) : GlobalDeletePlan is { } globalDelete ? globalDelete(binding, env, deleteGlobal) : LocalOnlyPlan is { } localOnly ? localOnly(binding, env, includeLocalOnly) : PushPlan(binding, env);
        return Task.FromResult(PlanRows.Preview(plan, PushOrigin.LocalFiles));
    }

    public Task<PushPreview> PreviewDraftAsync(RemoteDraft draft, CancellationToken ct) =>
        Task.FromResult(PlanRows.Preview((DraftPlan ?? (d => PushPlan(d.Binding, d.Environment)))(draft), PushOrigin.Draft));

    public PushPreview Select(PushPreview preview, IReadOnlySet<string> keys)
    {
        Selections.Add(new HashSet<string>(keys));
        return _rules.Select(preview, keys);
    }

    public IReadOnlyList<ApplyBlock> Check(PushPreview selected, ApplyConfirmation confirmation) => _rules.Check(selected, confirmation);

    public async Task<ApplyResult> ApplyAsync(PushPreview selected, ApplyConfirmation confirmation, CancellationToken ct)
    {
        Applied.Add((selected, confirmation));
        if (ApplyGate is { } gate)
        {
            await gate.Task;
        }

        return ApplyResult;
    }

    public Task<IReadOnlyList<AzureResource>> ListVaultsAsync(CancellationToken ct) => Task.FromResult(Vaults);

    public Task<PullPreview> PreviewPullAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct) =>
        Task.FromResult(PullPreview ?? new PullPreview(binding, env, [], [], []));

    /// <summary>The <see cref="PullOptions.ConfirmedEnvironment"/> of every pull, in order.</summary>
    public List<string?> Confirmed { get; } = [];

    public Task<PullResult> PullAsync(ProjectBinding binding, ConfigEnvironment env, bool force, CancellationToken ct) =>
        PullAsync(binding, env, new PullOptions(force), ct);

    public Task<PullResult> PullAsync(ProjectBinding binding, ConfigEnvironment env, PullOptions options, CancellationToken ct)
    {
        var force = options.Force;
        if (Unmanaged.Count > 0 && !force && !options.ConfirmUnmanaged)
        {
            return Task.FromResult(new PullResult(env.Name, 0, 0, true, Unmanaged) { BlockReason = PullBlockReason.UnmanagedLocalKeys });
        }

        Confirmed.Add(options.ConfirmedEnvironment);
        Pulls.Add((env, force));
        return Task.FromResult(PullResults.Count > 0 ? PullResults.Dequeue() : new PullResult(env.Name, 2, 1, false, []));
    }

    /// <summary>Results of selective pulls, in order; a default success (all keys written) when empty.</summary>
    public Queue<PullResult> SelectedResults { get; } = new();

    /// <summary>The <see cref="PullOptions.ConfirmedEnvironment"/> of every selective pull, in order.</summary>
    public List<string?> SelectedConfirmed { get; } = [];

    public Task<PullResult> PullSelectedAsync(ProjectBinding binding, ConfigEnvironment env, IReadOnlyCollection<string> keys, CancellationToken ct) =>
        PullSelectedAsync(binding, env, keys, new PullOptions(), ct);

    public Task<PullResult> PullSelectedAsync(ProjectBinding binding, ConfigEnvironment env, IReadOnlyCollection<string> keys, PullOptions options, CancellationToken ct)
    {
        PulledSelected.Add(keys);
        SelectedConfirmed.Add(options.ConfirmedEnvironment);
        return Task.FromResult(SelectedResults.Count > 0 ? SelectedResults.Dequeue() : new PullResult(env.Name, keys.Count, 0, false, []));
    }

    public Task ResolveConflictAsync(ProjectBinding binding, ConfigEnvironment env, string key, ConflictChoice choice, CancellationToken ct)
    {
        Resolved.Add((key, choice));
        return Task.CompletedTask;
    }
}
