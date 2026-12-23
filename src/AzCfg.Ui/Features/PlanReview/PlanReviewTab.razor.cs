using AzCfg.Core.Model;
using AzCfg.Core.Plans;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Operations;
using AzCfg.Ui.Application.PlanReview;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Components.Common;
using AzCfg.Ui.Features.Environments;
using AzCfg.Ui.Features.Sync;
using Microsoft.AspNetCore.Components;
using Microsoft.FluentUI.AspNetCore.Components;

namespace AzCfg.Ui.Features.PlanReview;

/// <summary>
/// The Review plan tab (ADR 0024 D7): the rows of a plan file or of a transfer prepared in Compare, grouped as needs input, blocked,
/// ready and no change, checked against Azure. Not ready rows cannot be selected and say why; input is typed into the row and kept in
/// memory only; a stale row shows what is in Azure now and offers Plan again (the file on disk is never rewritten). The final step is the
/// existing Apply review, with every confirmation of a push. All logic is in <see cref="PlanReviewService"/>.
/// </summary>
public sealed partial class PlanReviewTab : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private bool _busy;

    [Inject] private PlanReviews Reviews { get; set; } = default!;

    [Inject] private PlanReviewService Service { get; set; } = default!;

    [Inject] private WorkspaceState Workspace { get; set; } = default!;

    [Inject] private EnvironmentLoader Loader { get; set; } = default!;

    [Inject] private ProjectSessions Sessions { get; set; } = default!;

    [Inject] private IDialogService Dialogs { get; set; } = default!;

    [Inject] private INotificationService Notifications { get; set; } = default!;

    [Inject] private IOperationRunner Runner { get; set; } = default!;

    [Inject] private TimeProvider Time { get; set; } = default!;

    [Parameter, EditorRequired] public WorkbenchTab Tab { get; set; } = default!;

    private PlanReviewState? State => Reviews.Find(Tab.Descriptor.PlanId);

    private bool Busy => _busy || Runner.Running.Any(o => o.Kind == OperationKind.Write);

    private IReadOnlyList<PlanReviewGroup> Groups => State?.Check is { } check ? PlanReviewRows.Group(check, State.Applied) : [];

    private IEnumerable<PlanReviewRow> Rows => Groups.SelectMany(g => g.Rows);

    private int ReadyCount => Rows.Count(r => r.Selectable);

    private bool AllSelected => ReadyCount > 0 && State is { } state && Rows.Where(r => r.Selectable).All(r => state.Selected.Contains(r.Id));

    private string Direction => State?.File is { } file
        ? file.Source is { } source ? $"{source.Environment} → {file.Target.Environment}" : $"edit of {file.Target.Environment}"
        : string.Empty;

    private string Age => State?.File is { } file ? PlanReviewText.Age(file.CreatedAt, Time.GetUtcNow()) : string.Empty;

    private string Summary => State?.Check is { } check
        ? $"{State.Selected.Count} of {ReadyCount} ready {(ReadyCount == 1 ? "row" : "rows")} selected · {check.Rows.Count - ReadyCount} not ready or unchanged"
        : string.Empty;

    private ConfigEnvironment? Target => State?.Check?.Plan.Environment;

    protected override async Task OnInitializedAsync()
    {
        Reviews.Replaced += OnReplaced;
        Runner.Changed += OnRunnerChanged;
        await EnsureCheckedAsync();
    }

    private void OnReplaced(string id)
    {
        if (id == Tab.Descriptor.PlanId)
        {
            _ = InvokeAsync(async () =>
            {
                await EnsureCheckedAsync();
                StateHasChanged();
            });
        }
    }

    private void OnRunnerChanged() => _ = InvokeAsync(StateHasChanged);

    /// <summary>The first check, once the person's environments are known.</summary>
    private async Task EnsureCheckedAsync()
    {
        if (State is not { Error: null, Check: null, CheckError: null })
        {
            return;
        }

        if (Workspace.Environments is null && Loader.LoadIfNeededAsync(_cts.Token) is { } loading)
        {
            await loading;
        }

        await CheckAsync();
    }

    private Task CheckAsync() => RunAsync(state => Service.CheckAsync(state, _cts.Token));

    private Task SetVaultAsync(AzureResource vault) => RunAsync(state => Service.SetVaultAsync(state, vault.Endpoint, _cts.Token));

    private Task GiveInputAsync(PlanReviewRow row, PlanInput input) => RunAsync(state => Service.SetInputAsync(state, row.Id, input, _cts.Token));

    private Task ClearInputAsync(PlanReviewRow row) => RunAsync(state => Service.ClearInputAsync(state, row.Id, _cts.Token));

    private Task PlanAgainAsync(PlanReviewRow row) => RunAsync(state => Service.PlanAgainAsync(state, row.Id, _cts.Token));

    private async Task RunAsync(Func<PlanReviewState, Task> work)
    {
        if (State is not { } state)
        {
            return;
        }

        _busy = true;
        StateHasChanged();
        try
        {
            await work(state);
        }
        finally
        {
            _busy = false;
        }
    }

    private void Select(PlanReviewRow row, ChangeEventArgs e) => State?.Select(row.Id, e.Value is true);

    private void ToggleAll(ChangeEventArgs e) => State?.SelectAll(e.Value is true);

    /// <summary>The existing Apply review, then the typed name of a protected environment; the apply itself is the service's.</summary>
    private async Task ReviewAndApplyAsync()
    {
        if (State is not { Check: { } check } state || Busy || state.Selected.Count == 0)
        {
            return;
        }

        var ids = state.Selected.ToHashSet();
        var plan = PlanReviewApply.SelectedPlan(check, ids);
        var environment = plan.Environment;
        var review = await Dialogs.ShowApplyAsync(environment.Name, PlanReviewApply.Changes(plan), plan.TouchesGlobal, PlanReviewApply.ExistingSecrets(plan));
        if (review is null)
        {
            return;
        }

        if (review.RemainingKeys is { } keys)
        {
            ids = PlanReviewApply.Remaining(ids, keys);
            plan = PlanReviewApply.SelectedPlan(check, ids);
        }

        var count = ids.Count;
        if (count == 0
            || (environment.IsProtected
                && !await Dialogs.ConfirmTypedAsync($"Apply to {environment.Name}", $"Apply {count} {(count == 1 ? "change" : "changes")} to {environment.Name}?", environment.Name)))
        {
            return;
        }

        var options = new ApplyOptions(environment.IsProtected ? environment.Name : null, review.GlobalConfirmed, review.ExistingSecretsConfirmed);
        if (PlanReviewApply.Blockers(plan, options).Count > 0)
        {
            state.ApplyMessage = "A confirmation is missing; nothing was written.";
            return;
        }

        PlanApplyOutcome? outcome = null;
        await RunAsync(async s => outcome = await Service.ApplyAsync(s, ids, options, CancellationToken.None));
        if (outcome is { Kind: PlanApplyKind.Applied or PlanApplyKind.Partial })
        {
            Sessions.InvalidateAll();
        }

        await Notifications.ToastAsync(outcome?.Message ?? "The plan was not applied.", outcome?.Kind switch
        {
            PlanApplyKind.Applied => ToastIntent.Success,
            PlanApplyKind.Partial or PlanApplyKind.NothingWritten => ToastIntent.Warning,
            _ => ToastIntent.Error,
        });
    }

    private static string GivenText(PlanInput input) => input switch
    {
        PlanInput.Link link => $"Linked to the existing secret {link.SecretName}.",
        PlanInput.Value { KeepPlain: true } => "A value was given (hidden); it is kept as a plain setting.",
        _ => "A value was given (hidden).",
    };

    public void Dispose()
    {
        Reviews.Replaced -= OnReplaced;
        Runner.Changed -= OnRunnerChanged;
        _cts.Cancel();
        _cts.Dispose();
    }
}
