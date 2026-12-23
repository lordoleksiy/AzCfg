using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Plans;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Configuration;
using AzCfg.Ui.Application.Operations;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Application.Workspace;

namespace AzCfg.Ui.Application.PlanReview;

/// <summary>
/// Opens, checks and applies plans of the Review plan tab (scoped, ADR 0024 D7). Opening makes no Azure call: the tab checks the plan
/// itself once the environments are loaded. Every Azure call goes through <see cref="IOperationRunner"/>. The plan file on disk is never
/// written; typed values stay in <see cref="PlanReviewState.Inputs"/> and are cleared after an apply.
/// </summary>
public sealed class PlanReviewService(
    IPlanFileLoader loader,
    IPlanFileService plans,
    IWorkspaceService workspaceService,
    PlanReviews reviews,
    WorkspaceState workspace,
    WorkbenchNavigator navigator,
    IOperationRunner runner) : IPlanReviewOpener
{
    private IReadOnlyList<ConfigEnvironment> Environments => workspace.Environments?.Environments ?? [];

    /// <summary>
    /// Reads the plan file and opens its tab; an unusable file opens a tab that says why. <paramref name="preferPath"/> is the path of the
    /// launch (the project under it wins when several are bound to the service).
    /// </summary>
    public async Task OpenFileAsync(string path, string? preferPath, CancellationToken ct) => await OpenAsync(path, preferPath, ct);

    /// <inheritdoc cref="OpenFileAsync"/>
    public async Task<PlanReviewState> OpenAsync(string path, string? preferPath, CancellationToken ct)
    {
        var id = $"file:{path}";
        var name = Path.GetFileName(path);
        var result = await runner.RunAsync($"Read plan {name}", OperationKind.Read, token => loader.LoadAsync(path, preferPath, token), ct);
        var state = result switch
        {
            OperationResult<PlanFileLoad>.Success { Value: { File: { } file, Binding: { } binding } } => PlanReviewState.FromFile(id, "Review plan", name, binding, file),
            OperationResult<PlanFileLoad>.Success { Value.Error: { } error } => PlanReviewState.Failed(id, "Review plan", name, error),
            OperationResult<PlanFileLoad>.Failed failed => PlanReviewState.Failed(id, "Review plan", name, failed.Message),
            _ => PlanReviewState.Failed(id, "Review plan", name, "The plan file was not read."),
        };
        reviews.Add(state);
        navigator.OpenPlanReview(id, "Review plan");
        return state;
    }

    public async Task<string?> OpenTransferAsync(ProjectBinding binding, CompareSide left, CompareSide right, CancellationToken ct) =>
        (await PrepareTransferAsync(binding, left, right, ct)).Error;

    /// <summary>
    /// Makes the transfer plan of Compare in memory and opens it in the Review plan tab; no state with an error when it cannot be made
    /// (sides that do not fit, or Azure failed).
    /// </summary>
    public async Task<(PlanReviewState? State, string? Error)> PrepareTransferAsync(ProjectBinding binding, CompareSide left, CompareSide right, CancellationToken ct)
    {
        if (ComparePair.Refusal(left, right) is { } refusal)
        {
            return (null, refusal);
        }

        var (from, to) = (((CompareSide.Environment)left).Env.Name, ((CompareSide.Environment)right).Env.Name);
        var result = await runner.RunAsync($"Prepare transfer {from} → {to}", OperationKind.Read, token => TransferPlans.CreateAsync(plans, binding, left, right, token), ct);
        if (result is not OperationResult<PlanFile>.Success { Value: var file })
        {
            return (null, (result as OperationResult<PlanFile>.Failed)?.Message ?? "The transfer was cancelled.");
        }

        var id = $"transfer:{binding.RepoPath}:{from}->{to}";
        var title = $"Transfer {from} → {to}";
        var state = PlanReviewState.FromTransfer(id, title, binding, file);
        reviews.Add(state);
        navigator.OpenPlanReview(id, title);
        return (state, null);
    }

    /// <summary>Checks every row against Azure now, with the typed inputs (Read); a failure lands in <see cref="PlanReviewState.CheckError"/>.</summary>
    public async Task CheckAsync(PlanReviewState state, CancellationToken ct)
    {
        if (state is not { Binding: { } binding, File: { } file })
        {
            return;
        }

        var inputs = state.Inputs.ToDictionary();
        var result = await runner.RunAsync($"Check plan for {file.Target.Environment}", OperationKind.Read,
            token => plans.CheckAsync(binding, Environments, file, inputs, token), ct);
        switch (result)
        {
            case OperationResult<PlanCheck>.Success success:
                state.SetCheck(success.Value);
                break;
            case OperationResult<PlanCheck>.Failed failed:
                state.CheckError = failed.Message;
                break;
        }
    }

    /// <summary>
    /// Gives the row its input and checks again. An input the row cannot take (<see cref="ArgumentException"/> of the check) is dropped again
    /// and reported in <see cref="PlanReviewState.CheckError"/>.
    /// </summary>
    public async Task SetInputAsync(PlanReviewState state, ScopedKey id, PlanInput input, CancellationToken ct)
    {
        state.SetInput(id, input);
        await CheckAsync(state, ct);
        if (state.CheckError is not null)
        {
            state.RemoveInput(id);
        }
    }

    public async Task ClearInputAsync(PlanReviewState state, ScopedKey id, CancellationToken ct)
    {
        if (state.RemoveInput(id))
        {
            await CheckAsync(state, ct);
        }
    }

    /// <summary>
    /// <see cref="PlanFileRows.PlanAgain"/> for a stale row, with the check the person has on screen, then checks again. The file on disk is not
    /// rewritten.
    /// </summary>
    public async Task PlanAgainAsync(PlanReviewState state, ScopedKey id, CancellationToken ct)
    {
        if (state is not { File: { } file, Check: { } check })
        {
            return;
        }

        state.SetFile(PlanFileRows.PlanAgain(file, check, new HashSet<ScopedKey> { id }));
        await CheckAsync(state, ct);
    }

    /// <summary>Saves <paramref name="vault"/> as the vault of the plan's target environment and checks again (a row blocked by an unknown vault).</summary>
    public async Task SetVaultAsync(PlanReviewState state, Uri vault, CancellationToken ct)
    {
        if (state is not { Binding: { } binding, File: { } file })
        {
            return;
        }

        var result = await runner.RunAsync($"Set vault for {file.Target.Environment}", OperationKind.Write,
            token => workspaceService.SetVaultAsync(binding, file.Target.Environment, vault, token), CancellationToken.None);
        if (result is OperationResult<ProjectBinding>.Success { Value: var updated })
        {
            state.SetBinding(updated);
            if (FindNode(binding) is { } node)
            {
                workspace.UpdateBinding(node.Id, updated);
            }

            await CheckAsync(state, ct);
        }
        else if (result is OperationResult<ProjectBinding>.Failed failed)
        {
            state.CheckError = failed.Message;
        }
    }

    /// <summary>
    /// Applies the rows <paramref name="ids"/> after the confirmations (<paramref name="options"/>). <c>Result == null</c>: nothing was written
    /// and the fresh check is shown. Otherwise the inputs are cleared, the outcome per row is kept and the plan is checked again.
    /// </summary>
    public async Task<PlanApplyOutcome> ApplyAsync(PlanReviewState state, IReadOnlySet<ScopedKey> ids, ApplyOptions options, CancellationToken ct)
    {
        if (state is not { Binding: { } binding, File: { } file })
        {
            return new PlanApplyOutcome(PlanApplyKind.Failed, 0, [], "There is no plan to apply.");
        }

        var inputs = state.Inputs.ToDictionary();
        var result = await runner.RunAsync($"Apply plan to {file.Target.Environment}", OperationKind.Write,
            token => plans.ApplyAsync(binding, Environments, file, ids, inputs, options, token), CancellationToken.None);
        switch (result)
        {
            case OperationResult<PlanApplyResult>.Success { Value: { Result: null } refused }:
                state.SetCheck(refused.Check);
                state.ApplyMessage = "Nothing was written: a selected row is no longer ready. The rows show the current state.";
                return new PlanApplyOutcome(PlanApplyKind.NothingWritten, 0, [], state.ApplyMessage);
            case OperationResult<PlanApplyResult>.Success { Value: { Result: { } applied, Check: var written } }:
                // The store reports failed keys as it stores them ("orders:Api:Url"), not as the plan names them.
                var failed = applied.Failed.ToHashSet(StringComparer.Ordinal);
                state.SetOutcomes(ids.Select(i => KeyValuePair.Create(i, failed.Contains(KeyMapper.ToStoreKey(i.Scope, binding.Service, i.Key)) ? PlanRowOutcome.Conflict : PlanRowOutcome.Applied)), written);
                state.ClearInputs();
                state.ApplyMessage = failed.Count == 0
                    ? $"Applied {applied.Applied} {(applied.Applied == 1 ? "change" : "changes")} to {file.Target.Environment}."
                    : $"Applied {applied.Applied}; {failed.Count} changed in Azure meanwhile (412) and were not written: {string.Join(", ", failed.Order(StringComparer.Ordinal))}.";
                await CheckAsync(state, ct);
                return new PlanApplyOutcome(failed.Count == 0 ? PlanApplyKind.Applied : PlanApplyKind.Partial, applied.Applied, applied.Failed, state.ApplyMessage);
            case OperationResult<PlanApplyResult>.Failed failure:
                state.ApplyMessage = null;
                state.CheckError = failure.Message;
                return new PlanApplyOutcome(PlanApplyKind.Failed, 0, [], failure.Message);
            default:
                return new PlanApplyOutcome(PlanApplyKind.Failed, 0, [], null);
        }
    }

    private ProjectNode? FindNode(ProjectBinding binding) =>
        workspace.Tree is { } tree
            ? tree.Solutions.SelectMany(s => s.Projects).Concat(tree.LooseProjects).FirstOrDefault(n => n.Binding?.RepoPath == binding.RepoPath)
            : null;
}
