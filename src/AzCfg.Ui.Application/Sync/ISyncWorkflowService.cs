using AzCfg.Core.Model;
using AzCfg.Core.Sync;

namespace AzCfg.Ui.Application.Sync;

public interface ISyncWorkflowService
{
    /// <summary>Active env only (AD-8), else <see cref="InvalidOperationException"/>. <c>PlanPushAsync(LocalFiles(includeDeletes))</c>.</summary>
    Task<PushPreview> PreviewPushAsync(ProjectBinding binding, ConfigEnvironment env, bool includeDeletes, CancellationToken ct);

    /// <summary>
    /// As <see cref="PreviewPushAsync(ProjectBinding, ConfigEnvironment, bool, CancellationToken)"/>, plus the local-only keys of a
    /// tracked <c>appsettings*.json</c> the user checked (<see cref="SyncPlan.LocalOnly"/>, ADR 0017 D3): they enter the plan as
    /// <c>LocalAdded</c> (<see cref="PushSource.LocalFiles.IncludeLocalOnly"/>).
    /// </summary>
    Task<PushPreview> PreviewPushAsync(ProjectBinding binding, ConfigEnvironment env, bool includeDeletes, IReadOnlyList<string> includeLocalOnly, CancellationToken ct);

    /// <summary>
    /// As the overload above, plus the global keys whose local deletion the user checked (ADR 0018 D3): each becomes the pattern
    /// <c>global:&lt;Key&gt;</c> of <see cref="PushSource.LocalFiles.DeleteGlobal"/>; without it the plan reports <c>DeleteSkipped</c>.
    /// </summary>
    Task<PushPreview> PreviewPushAsync(ProjectBinding binding, ConfigEnvironment env, bool includeDeletes, IReadOnlyList<string> includeLocalOnly, IReadOnlyList<string> deleteGlobal, CancellationToken ct);

    /// <summary>
    /// As the overload above, plus the keys of new secret-like secrets of a shared values/secrets target to push as plain values
    /// (<see cref="PushSource.LocalFiles.KeepPlain"/>, ADR 0018 amendment 1, A1).
    /// </summary>
    Task<PushPreview> PreviewPushAsync(ProjectBinding binding, ConfigEnvironment env, bool includeDeletes, IReadOnlyList<string> includeLocalOnly, IReadOnlyList<string> deleteGlobal, IReadOnlyList<string> keepPlain, CancellationToken ct);

    /// <summary>
    /// As the overload above, plus the user's choice per new secret: link to an existing secret, or <c>LinkTo = null</c> to write the local value
    /// (<see cref="PushSource.LocalFiles.SecretChoices"/>, ADR 0018 amendment 2, B3).
    /// </summary>
    Task<PushPreview> PreviewPushAsync(ProjectBinding binding, ConfigEnvironment env, bool includeDeletes, IReadOnlyList<string> includeLocalOnly, IReadOnlyList<string> deleteGlobal, IReadOnlyList<string> keepPlain, IReadOnlyList<SecretChoice> secretChoices, CancellationToken ct);

    /// <summary><c>PlanPushAsync(IDraftService.ToPushSource(draft))</c>; any env.</summary>
    Task<PushPreview> PreviewDraftAsync(RemoteDraft draft, CancellationToken ct);

    /// <summary>Core <c>PlanSelection.Select</c>; rows filtered accordingly.</summary>
    PushPreview Select(PushPreview preview, IReadOnlySet<string> keys);

    /// <summary><see cref="ApplyBlock.NothingSelected"/> (no changes) + Core <c>ApplyGuard</c> mapped 1:1.</summary>
    IReadOnlyList<ApplyBlock> Check(PushPreview selected, ApplyConfirmation confirmation);

    Task<ApplyResult> ApplyAsync(PushPreview selected, ApplyConfirmation confirmation, CancellationToken ct);

    /// <summary>Ordered by name.</summary>
    Task<IReadOnlyList<AzureResource>> ListVaultsAsync(CancellationToken ct);

    /// <summary>Active env only. From <c>DiffAsync</c>.</summary>
    Task<PullPreview> PreviewPullAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct);

    Task<PullResult> PullAsync(ProjectBinding binding, ConfigEnvironment env, bool force, CancellationToken ct);

    /// <summary>
    /// Pull with <see cref="PullOptions"/> (ADR 0017 D5): <see cref="PullOptions.ConfirmedEnvironment"/> is the typed name a
    /// protected environment needs before a tracked <c>appsettings*.json</c> is written, <see cref="PullOptions.ConfirmUnmanaged"/> lets a pull
    /// without a snapshot remove or change local keys (ADR 0013 amendment 2); a blocked result names its
    /// <see cref="PullResult.BlockReason"/>.
    /// </summary>
    Task<PullResult> PullAsync(ProjectBinding binding, ConfigEnvironment env, PullOptions options, CancellationToken ct);

    Task<PullResult> PullSelectedAsync(ProjectBinding binding, ConfigEnvironment env, IReadOnlyCollection<string> keys, CancellationToken ct);

    /// <summary>Pull of <paramref name="keys"/> with <see cref="PullOptions"/> (typed name of a protected environment, ADR 0017 D5).</summary>
    Task<PullResult> PullSelectedAsync(ProjectBinding binding, ConfigEnvironment env, IReadOnlyCollection<string> keys, PullOptions options, CancellationToken ct);

    Task ResolveConflictAsync(ProjectBinding binding, ConfigEnvironment env, string key, ConflictChoice choice, CancellationToken ct);
}
