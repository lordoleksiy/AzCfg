using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Operations;
using AzCfg.Ui.Application.Security;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Application.Sync;
using AzCfg.Ui.Application.Workspace;
using AzCfg.Ui.Components.Common;
using AzCfg.Ui.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.FluentUI.AspNetCore.Components;

namespace AzCfg.Ui.Features.Sync;

/// <summary>
/// Push of local files (active environment only) or of the pending Azure edits (any environment): conflicts with Keep local /
/// Keep remote, selectable changes (<see cref="ISyncWorkflowService.Select"/>), warnings, the vault picker and the apply flow
/// (summary + global checkbox, typed confirmation for a protected environment, <see cref="ISyncWorkflowService.Check"/>).
/// </summary>
public sealed partial class PushView : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly HashSet<string> _selected = new(StringComparer.Ordinal);
    private PushPreview? _preview;
    private PushPreview? _selection;
    private bool _includeDeletes;
    private readonly SortedSet<string> _includeLocalOnly = new(StringComparer.Ordinal);
    private readonly SortedSet<string> _deleteGlobal = new(StringComparer.Ordinal);
    private readonly SortedSet<string> _keepPlain = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Key, ConfigScope Scope), string?> _secretChoices = [];
    private ChangeRow? _linkFor;
    private bool _busy;
    private string? _loadError;
    private string? _applyError;
    private string? _selectedKey;
    private IDisposable? _command;
    private BasketReview? _review;

    [Inject] private ISyncWorkflowService Workflow { get; set; } = default!;

    [Inject] private IDraftService Drafts { get; set; } = default!;

    [Inject] private IWorkspaceService WorkspaceService { get; set; } = default!;

    [Inject] private WorkspaceState Workspace { get; set; } = default!;

    [Inject] private TabsState Tabs { get; set; } = default!;

    [Inject] private IOperationRunner Runner { get; set; } = default!;

    [Inject] private IDialogService Dialogs { get; set; } = default!;

    [Inject] private INotificationService Notifications { get; set; } = default!;

    [Inject] private SyncCommandTargets Targets { get; set; } = default!;

    [Parameter, EditorRequired] public ProjectSession Session { get; set; } = default!;

    [Parameter, EditorRequired] public ProjectBinding Binding { get; set; } = default!;

    [Parameter, EditorRequired] public ConfigEnvironment Environment { get; set; } = default!;

    /// <summary>Local files (Sync › Push) or the session's draft of <see cref="Environment"/> (Sync › Pending edits).</summary>
    [Parameter, EditorRequired] public PushOrigin Origin { get; set; }

    /// <summary>The basket lane of this view (ADR 0021 D3): local files → Push, the draft → Edits.</summary>
    private SyncLane Lane => Origin == PushOrigin.Draft ? SyncLane.Edits : SyncLane.Push;

    private ProjectBinding CurrentBinding => Workspace.FindProject(Session.ProjectId)?.Binding ?? Binding;

    private bool Busy => _busy || Runner.Running.Any(o => o.Kind == OperationKind.Write);

    private bool AllSelected => _preview is { } p && p.Changes.All(c => _selected.Contains(c.Key));

    /// <summary>Blocks that disable Apply; the confirmations are asked for by the apply flow itself.</summary>
    private IReadOnlyList<ApplyBlock> HardBlocks =>
        _selection is null ? [ApplyBlock.NothingSelected] : Workflow.Check(_selection, new ApplyConfirmation(Environment.Name, true, true));

    private bool CanApply => !Busy && HardBlocks.Count == 0;

    private string? BlockedText =>
        _selection is null ? null
        : string.Join("; ", (HardBlocks.Count > 0 ? HardBlocks : Workflow.Check(_selection, new ApplyConfirmation(null, false))).Select(SyncText.Block)) is { Length: > 0 } text ? text : null;

    private string ApplyText => Origin == PushOrigin.Draft ? $"Apply edits to {Environment.Name}" : $"Apply to {Environment.Name}";

    private string Summary
    {
        get
        {
            if (_preview is null || _selection is null)
            {
                return string.Empty;
            }

            var secrets = _selection.Changes.Count(c => c.IsSecret);
            List<string> parts = [$"{_selection.Changes.Count} of {_preview.Changes.Count} changes"];
            if (secrets > 0)
            {
                parts.Add($"{secrets} {(secrets == 1 ? "secret" : "secrets")}");
            }

            if (_selection.Plan.TouchesGlobal)
            {
                parts.Add("touches global");
            }

            return string.Join(" · ", parts);
        }
    }

    protected override async Task OnInitializedAsync()
    {
        Runner.Changed += OnRunnerChanged;
        _command = Targets.Register(Session.ProjectId,
            new UiCommand(CommandIds.SyncApply, ApplyText, "Sync", null, () => InvokeAsync(ApplyAsync), () => CanApply));
        await LoadAsync();
    }

    private static string Shown(bool isSecret, string? value) => isSecret ? SecretPolicy.Mask : value ?? "—";

    private async Task LoadAsync()
    {
        _loadError = null;
        var result = Origin == PushOrigin.Draft
            ? Session.DraftFor(Environment.Name) is { } draft
                ? await Runner.RunAsync($"Review edits for {Environment.Name}", OperationKind.Read, ct => Workflow.PreviewDraftAsync(draft, ct), _cts.Token)
                : null
            : await Runner.RunAsync($"Preview push to {Environment.Name}", OperationKind.Read,
                ct => Workflow.PreviewPushAsync(CurrentBinding, Environment, _includeDeletes, [.. _includeLocalOnly], [.. _deleteGlobal], [.. _keepPlain],
                    [.. _secretChoices.Select(c => new SecretChoice(c.Key.Key, c.Key.Scope, c.Value))], ct), _cts.Token);
        switch (result)
        {
            case OperationResult<PushPreview>.Success s:
                _preview = s.Value;
                _review = BasketReview.From(s.Value.Changes.Select(c => c.Key), Session.BasketFor(Environment.Name, Lane));
                _selected.Clear();
                _selected.UnionWith(_review.Preselected);
                Reselect();
                break;
            case OperationResult<PushPreview>.Failed f:
                _loadError = f.Message;
                break;
        }
    }

    /// <summary>The changes outside the basket join it and the selection (ADR 0021 D3).</summary>
    private void AddOutside()
    {
        if (_review is not { Outside.Count: > 0 } review)
        {
            return;
        }

        Session.AddToBasket(Environment.Name, Lane, review.Outside);
        _selected.UnionWith(review.Outside);
        _review = review with { Outside = [] };
        Reselect();
    }

    /// <summary>Remove from basket: the key leaves the basket and the selection; nothing changes on disk or in Azure.</summary>
    private void RemoveFromBasket(string key)
    {
        Session.RemoveFromBasket(Environment.Name, Lane, [key]);
        _selected.Remove(key);
        Reselect();
    }

    /// <summary>
    /// Discard change (ADR 0021 D3): local files — the key is pulled from Azure, which undoes the local change; the draft — the key is
    /// reverted. Then it leaves the basket and the plan is made again.
    /// </summary>
    private async Task DiscardAsync(ChangeRow row)
    {
        if (Origin == PushOrigin.Draft)
        {
            if (Session.DraftFor(Environment.Name) is { } draft)
            {
                var reverted = Drafts.Revert(draft, new DraftKey(row.Scope, row.Key));
                Session.SetDraft(Environment.Name, reverted, Drafts.PendingKeys(reverted).Count);
            }
        }
        else
        {
            OperationResult<PullResult>? result = null;
            await RunBusyAsync(async () => result = await Runner.RunAsync($"Discard local change of {row.Key}", OperationKind.Write,
                ct => Workflow.PullSelectedAsync(CurrentBinding, Environment, [row.Key], new PullOptions(ConfirmUnmanaged: true), ct), CancellationToken.None)); // discarding is the confirmation
            Session.Invalidate(InvalidationCause.LocalWrite);
            if (result is not OperationResult<PullResult>.Success { Value.Blocked: false })
            {
                await Notifications.ToastAsync($"Could not discard {row.Key}: {(result as OperationResult<PullResult>.Failed)?.Message ?? "the pull was blocked"}", ToastIntent.Error);
                return;
            }
        }

        Session.RemoveFromBasket(Environment.Name, Lane, [row.Key]);
        await LoadAsync();
    }

    private void Reselect() => _selection = _preview is null ? null : Workflow.Select(_preview, _selected);

    private void Toggle(string key, ChangeEventArgs e)
    {
        if (e.Value is true)
        {
            _selected.Add(key);
        }
        else
        {
            _selected.Remove(key);
        }

        Reselect();
    }

    private void ToggleAll(ChangeEventArgs e)
    {
        _selected.Clear();
        if (e.Value is true && _preview is not null)
        {
            _selected.UnionWith(_preview.Changes.Select(c => c.Key));
        }

        Reselect();
    }

    /// <summary>
    /// Local-only keys of a tracked <c>appsettings*.json</c> (ADR 0017 D3): the plan's <see cref="SyncPlan.LocalOnly"/> (not pushed)
    /// plus the ones already checked (now in the plan as additions), ordinal.
    /// </summary>
    private IReadOnlyList<string> LocalOnlyKeys =>
        _preview is null ? [] : [.. _preview.Plan.LocalOnly.Union(_includeLocalOnly, StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>
    /// Global keys deleted locally (ADR 0018 D3): the <c>DeleteSkipped</c> warnings about a global key plus the ones already
    /// checked (now planned as deletes), only while deletions are included.
    /// </summary>
    private IReadOnlyList<string> GlobalDeleteKeys =>
        _preview is null || !_includeDeletes
            ? []
            : [.. _preview.Warnings.Where(IsGlobalDeleteSkipped).Select(w => w.Key).Union(_deleteGlobal, StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    private static bool IsGlobalDeleteSkipped(SyncWarning w) =>
        w.Kind == SyncWarningKind.DeleteSkipped && w.Message.Contains("global key", StringComparison.Ordinal);

    private async Task ToggleGlobalDeleteAsync(string key, ChangeEventArgs e)
    {
        if (e.Value is true)
        {
            _deleteGlobal.Add(key);
        }
        else
        {
            _deleteGlobal.Remove(key);
        }

        await LoadAsync();
    }

    /// <summary>A checked local-only key enters the plan as an addition; the preview is planned again.</summary>
    private async Task ToggleLocalOnlyAsync(string key, ChangeEventArgs e)
    {
        if (e.Value is true)
        {
            _includeLocalOnly.Add(key);
        }
        else
        {
            _includeLocalOnly.Remove(key);
        }

        await LoadAsync();
    }

    /// <summary>
    /// "Keep as plain value" on a new secret of a shared target (ADR 0018 amendment 1, A1) and its undo: the key joins or leaves
    /// <c>KeepPlain</c> and the preview is planned again.
    /// </summary>
    private async Task SetKeepPlainAsync(string key, bool keep)
    {
        if (keep)
        {
            _keepPlain.Add(key);
        }
        else
        {
            _keepPlain.Remove(key);
        }

        await LoadAsync();
    }

    /// <summary>"Link to existing" is offered for a new secret of the local files (their choice goes into the plan) or of the draft (through the draft).</summary>
    private bool CanLink(ChangeRow row) => row.CanLinkExisting && (Origin == PushOrigin.Draft || row.IsNewKey);

    private bool CanCreateNew(ChangeRow row) =>
        Origin == PushOrigin.LocalFiles && (row.IsAutoLinked || _secretChoices.TryGetValue((row.Key, row.Scope), out var link) && link is not null);

    /// <summary>"Create new secret" (local files only): the key's choice becomes <c>LinkTo = null</c> and the preview is planned again.</summary>
    private async Task CreateNewAsync(ChangeRow row)
    {
        _secretChoices[(row.Key, row.Scope)] = null;
        await LoadAsync();
    }

    /// <summary>Links the key to the existing secret <paramref name="name"/>: a choice of the local-files push, or a reference in the draft.</summary>
    private async Task LinkAsync(string name)
    {
        if (_linkFor is not { } row)
        {
            return;
        }

        _linkFor = null;
        if (Origin == PushOrigin.Draft)
        {
            if (Session.DraftFor(Environment.Name) is not { } draft)
            {
                return;
            }

            try
            {
                StoreDraft(Drafts.SetSecretReference(draft, new DraftKey(row.Scope, row.Key), name));
            }
            catch (ArgumentException e)
            {
                await Notifications.ToastAsync(e.Message, ToastIntent.Error);
                return;
            }

            await LoadAsync();
            await UndoLinkAsync(() => StoreDraft(draft));
        }
        else
        {
            var chosen = _secretChoices.TryGetValue((row.Key, row.Scope), out var previous);
            _secretChoices[(row.Key, row.Scope)] = name;
            await LoadAsync();
            await UndoLinkAsync(() =>
            {
                if (chosen)
                {
                    _secretChoices[(row.Key, row.Scope)] = previous;
                }
                else
                {
                    _secretChoices.Remove((row.Key, row.Scope));
                }
            });
        }
    }

    /// <summary>A link that cannot be planned (no such secret, or it is disabled) is undone and planned again, so the review stays usable.</summary>
    private async Task UndoLinkAsync(Action undo)
    {
        if (_loadError is not { } error)
        {
            return;
        }

        undo();
        await Notifications.ToastAsync(error, ToastIntent.Error);
        await LoadAsync();
    }

    private async Task ToggleDeletesAsync(ChangeEventArgs e)
    {
        _includeDeletes = e.Value is true;
        await LoadAsync();
    }

    private async Task RefreshPlanAsync()
    {
        _applyError = null;
        await LoadAsync();
    }

    private async Task ResolveAsync(string key, ConflictChoice choice)
    {
        await RunBusyAsync(async () =>
        {
            if (Origin == PushOrigin.Draft)
            {
                if (Session.DraftFor(Environment.Name) is not { } draft)
                {
                    return;
                }

                var result = await Runner.RunAsync($"Resolve conflict of {key}", OperationKind.Read, ct => Drafts.ResolveConflictAsync(draft, key, choice, ct), _cts.Token);
                if (result is OperationResult<RemoteDraft>.Success { Value: var resolved })
                {
                    Session.SetDraft(Environment.Name, resolved, Drafts.PendingKeys(resolved).Count);
                }
                else if (result is OperationResult<RemoteDraft>.Failed f)
                {
                    await Notifications.ToastAsync(f.Message, ToastIntent.Error);
                }
            }
            else
            {
                var result = await Runner.RunAsync($"Resolve conflict of {key}", OperationKind.Write,
                    ct => Workflow.ResolveConflictAsync(CurrentBinding, Environment, key, choice, ct), CancellationToken.None);
                Session.Invalidate(InvalidationCause.Refresh);
                if (result is OperationResult<bool>.Failed f)
                {
                    await Notifications.ToastAsync(f.Message, ToastIntent.Error);
                }
            }
        });
        await LoadAsync();
    }

    /// <summary>Opens the key in Browse, where its copies can be resolved (ADR 0020 D3).</summary>
    private void ResolveDuplicate(string key)
    {
        Session.Select(key);
        Session.SetMode(ProjectMode.Browse);
    }

    private async Task SetVaultAsync(AzureResource vault)
    {
        var updated = false;
        await RunBusyAsync(async () =>
        {
            var result = await Runner.RunAsync($"Set vault for {Environment.Name}", OperationKind.Write,
                ct => WorkspaceService.SetVaultAsync(CurrentBinding, Environment.Name, vault.Endpoint, ct), CancellationToken.None);
            if (result is OperationResult<ProjectBinding>.Success { Value: var binding })
            {
                Workspace.UpdateBinding(Session.ProjectId, binding);
                if (Origin == PushOrigin.Draft && Session.DraftFor(Environment.Name) is { } draft)
                {
                    Session.SetDraft(Environment.Name, draft with { Binding = binding }, Session.PendingCount(Environment.Name));
                }

                updated = true;
            }
            else if (result is OperationResult<ProjectBinding>.Failed f)
            {
                await Notifications.ToastAsync(f.Message, ToastIntent.Error);
            }
        });
        if (updated)
        {
            await LoadAsync();
        }
    }

    private async Task ApplyAsync()
    {
        if (_selection is not { } selection || !CanApply)
        {
            return;
        }

        var review = await Dialogs.ShowApplyAsync(Environment.Name, selection);
        if (review is null)
        {
            return;
        }

        // Counts, the typed prompt, Check and Apply follow the changes that remain after removals in the review.
        selection = review.Remaining(Workflow, selection);
        var count = selection.Changes.Count;
        if (Environment.IsProtected
            && !await Dialogs.ConfirmTypedAsync($"Apply to {Environment.Name}", $"Apply {count} {(count == 1 ? "change" : "changes")} to {Environment.Name}?", Environment.Name))
        {
            return;
        }

        var confirmation = new ApplyConfirmation(Environment.IsProtected ? Environment.Name : null, review.GlobalConfirmed, review.ExistingSecretsConfirmed);
        if (Workflow.Check(selection, confirmation).Count > 0)
        {
            return;
        }

        OperationResult<ApplyResult>? result = null;
        await RunBusyAsync(async () =>
        {
            _applyError = null;
            result = await Runner.RunAsync($"Apply {count} {(count == 1 ? "change" : "changes")} to {Environment.Name}", OperationKind.Write,
                ct => Workflow.ApplyAsync(selection, confirmation, ct), CancellationToken.None);
        });
        Session.Invalidate(InvalidationCause.RemoteWrite);
        if (result is OperationResult<ApplyResult>.Success { Value: var applied })
        {
            CompleteBasket(selection, applied);
        }

        switch (result)
        {
            case OperationResult<ApplyResult>.Success { Value.Failed.Count: 0 } ok:
                await Notifications.ToastAsync($"Applied {ok.Value.Applied} {(ok.Value.Applied == 1 ? "change" : "changes")} to {Environment.Name}", ToastIntent.Success);
                if (Origin == PushOrigin.Draft)
                {
                    await CompleteDraftAsync(selection.Changes.Select(c => c.Key).ToHashSet(StringComparer.Ordinal));
                }
                else
                {
                    await LoadAsync();
                }

                break;
            case OperationResult<ApplyResult>.Success { Value: var partial }:
                _applyError = $"{partial.Failed.Count} {(partial.Failed.Count == 1 ? "change" : "changes")} failed: {string.Join(", ", partial.Failed)} changed in Azure (412)";
                break;
            case OperationResult<ApplyResult>.Failed f:
                _applyError = f.Message;
                break;
        }
    }

    /// <summary>
    /// The basket holds key paths, <see cref="ApplyResult.Failed"/> the names of the target: scoped store keys of App Configuration,
    /// plain paths of App Settings. App Settings are written as a whole, so one failed key there means that no key was applied.
    /// </summary>
    private void CompleteBasket(PushPreview selection, ApplyResult result)
    {
        var isRemote = selection.Plan.Environment.Remote is not null;
        var reported = result.Failed.ToHashSet(StringComparer.Ordinal);
        var failed = selection.Changes
            .Where(c => reported.Contains(isRemote ? c.Key : KeyMapper.ToStoreKey(c.Scope, selection.Plan.Binding.Service, c.Key)))
            .Select(c => c.Key)
            .ToHashSet(StringComparer.Ordinal);
        var applied = isRemote && reported.Count > 0 ? [] : selection.Changes.Select(c => c.Key).Where(k => !failed.Contains(k));
        Session.CompleteBasket(Environment.Name, Lane, applied, failed);
    }

    /// <summary>
    /// After a successful apply of the draft: when every change was applied the draft is dropped; otherwise it is rebased on one fresh
    /// export (<see cref="IDraftService.CompleteAsync"/>) so the applied keys stop being pending and every other pending edit, with its
    /// secret value, stays. When the re-read fails the draft is kept as it is and the user is told.
    /// </summary>
    private async Task CompleteDraftAsync(IReadOnlySet<string> appliedKeys)
    {
        if (_preview is { } preview && preview.Conflicts.Count == 0 && preview.Changes.All(c => appliedKeys.Contains(c.Key)))
        {
            StoreDraft(null);
            return;
        }

        if (Session.DraftFor(Environment.Name) is not { } draft)
        {
            return;
        }

        var result = await Runner.RunAsync($"Update edits of {Environment.Name}", OperationKind.Read, ct => Drafts.CompleteAsync(draft, appliedKeys, ct), _cts.Token);
        if (result is OperationResult<RemoteDraft>.Success { Value: var rebased })
        {
            StoreDraft(Drafts.PendingKeys(rebased).Count == 0 ? null : rebased);
            await LoadAsync();
        }
        else
        {
            _applyError = $"The changes were applied, but the pending edits could not be refreshed ({(result as OperationResult<RemoteDraft>.Failed)?.Message ?? "cancelled"}). They are kept; use Refresh plan.";
        }
    }

    private void StoreDraft(RemoteDraft? draft)
    {
        Session.SetDraft(Environment.Name, draft, draft is null ? 0 : Drafts.PendingKeys(draft).Count);
        if (Tabs.Tabs.FirstOrDefault(t => t.Descriptor.ProjectId == Session.ProjectId) is { } tab)
        {
            Tabs.SetDirty(tab.Id, Session.TotalPending > 0);
        }
    }

    private async Task RunBusyAsync(Func<Task> work)
    {
        _busy = true;
        StateHasChanged();
        try
        {
            await work();
        }
        finally
        {
            _busy = false;
        }
    }

    private void OnRunnerChanged() => InvokeAsync(StateHasChanged);

    public void Dispose()
    {
        Runner.Changed -= OnRunnerChanged;
        _command?.Dispose();
        _cts.Cancel();
        _cts.Dispose();
    }
}
