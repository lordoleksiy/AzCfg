using AzCfg.Core.Migration;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Operations;
using AzCfg.Ui.Application.Remotes;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Application.Sync;
using AzCfg.Ui.Application.Workspace;
using AzCfg.Ui.Components.Common;
using AzCfg.Ui.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.FluentUI.AspNetCore.Components;

namespace AzCfg.Ui.Features.Sync;

/// <summary>
/// Sync › Migrate (ADR 0014 amendment 3 rule 4): the App Settings of the project's remotes in classification groups. Step 1 copies
/// the checked rows into App Configuration, "Mark Keep" leaves a key in App Settings, step 2 (separate, never automatic) removes
/// the keys App Configuration already holds. Values are plain only; a Key Vault reference shows as its secret name.
/// </summary>
public sealed partial class MigrateView : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly HashSet<(string Remote, string Key)> _checked = [];
    private MigrationView? _view;
    private IReadOnlyList<MigrationRow> _rows = [];
    private bool _busy;
    private string? _loadError;
    private string? _applyError;

    [Inject] private IMigrationWorkflowService Migration { get; set; } = default!;

    [Inject] private IRemoteService Remotes { get; set; } = default!;

    [Inject] private ISyncWorkflowService Workflow { get; set; } = default!;

    [Inject] private WorkspaceState Workspace { get; set; } = default!;

    [Inject] private IOperationRunner Runner { get; set; } = default!;

    [Inject] private IDialogService Dialogs { get; set; } = default!;

    [Inject] private INotificationService Notifications { get; set; } = default!;

    [Parameter, EditorRequired] public ProjectSession Session { get; set; } = default!;

    [Parameter, EditorRequired] public ProjectBinding Binding { get; set; } = default!;

    [Parameter, EditorRequired] public ConfigEnvironment Environment { get; set; } = default!;

    private static readonly (MigrationClassification Kind, string Title)[] AllGroups =
    [
        (MigrationClassification.MoveToService, "Move to service"),
        (MigrationClassification.GlobalCandidate, "Global candidates"),
        (MigrationClassification.Keep, "Keep"),
        (MigrationClassification.AlreadyThere, "Already in App Configuration"),
        (MigrationClassification.Drift, "Drift"),
    ];

    private ProjectBinding CurrentBinding => Workspace.FindProject(Session.ProjectId)?.Binding ?? Binding;

    private bool Busy => _busy || Runner.Running.Any(o => o.Kind == OperationKind.Write);

    private IEnumerable<(MigrationClassification Kind, string Title)> Groups =>
        AllGroups.Select(g => g.Kind == MigrationClassification.MoveToService ? (g.Kind, $"Move to {Binding.Service}") : g);

    private static bool IsSelectable(MigrationClassification kind) => kind is MigrationClassification.MoveToService or MigrationClassification.GlobalCandidate;

    private List<MigrationRow> Rows(MigrationClassification kind) => [.. _rows.Where(r => r.Classification == kind)];

    private bool AllChecked(List<MigrationRow> rows) => rows.All(r => _checked.Contains((r.Remote, r.Key)));

    private string Summary => _checked.Count == 0 ? string.Empty : $"{_checked.Count} selected";

    protected override async Task OnInitializedAsync()
    {
        Runner.Changed += OnRunnerChanged;
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _loadError = null;
        var bindings = AllBindings();
        var result = await Runner.RunAsync($"Review migration for {Environment.Name}", OperationKind.Read,
            ct => Migration.LoadAsync(bindings, Environment, ct), _cts.Token);
        switch (result)
        {
            case OperationResult<MigrationView>.Success s:
                _view = s.Value;
                var remotes = (CurrentBinding.Remotes ?? []).Select(r => r.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                _rows = [.. s.Value.Rows.Where(r => remotes.Contains(r.Remote)
                    && string.Equals(r.Service, CurrentBinding.Service, StringComparison.OrdinalIgnoreCase))];
                var present = _rows.Select(r => (r.Remote, r.Key)).ToHashSet();
                _checked.RemoveWhere(k => !present.Contains(k));
                break;
            case OperationResult<MigrationView>.Failed f:
                _loadError = f.Message;
                break;
        }
    }

    /// <summary>Every bound project of the workspace (global candidates need the other apps).</summary>
    private List<ProjectBinding> AllBindings()
    {
        var nodes = Workspace.Tree is { } tree ? tree.Solutions.SelectMany(s => s.Projects).Concat(tree.LooseProjects) : [];
        var bindings = nodes.Where(n => n.Id != Session.ProjectId).Select(n => n.Binding).OfType<ProjectBinding>().ToList();
        bindings.Add(CurrentBinding);
        return bindings;
    }

    private void Toggle(MigrationRow row, ChangeEventArgs e)
    {
        if (e.Value is true)
        {
            _checked.Add((row.Remote, row.Key));
        }
        else
        {
            _checked.Remove((row.Remote, row.Key));
        }
    }

    private void ToggleGroup(List<MigrationRow> rows, ChangeEventArgs e)
    {
        foreach (var row in rows)
        {
            if (e.Value is true)
            {
                _checked.Add((row.Remote, row.Key));
            }
            else
            {
                _checked.Remove((row.Remote, row.Key));
            }
        }
    }

    private void Compare(MigrationRow row)
    {
        var appEnv = Remotes.Resolve(CurrentBinding, Environment, row.Remote);
        Session.SetComparison(new CompareSide.Environment(appEnv), new CompareSide.Environment(Environment), null);
        Session.Select(row.Key);
        Session.SetMode(ProjectMode.Compare);
    }

    private async Task MarkKeepAsync(MigrationRow row)
    {
        await RunBusyAsync(async () =>
        {
            var result = await Runner.RunAsync($"Keep {row.Key} in App Settings", OperationKind.Write,
                ct => Remotes.AddKeepAsync(CurrentBinding, row.Remote, row.Key, ct), CancellationToken.None);
            if (result is OperationResult<ProjectBinding>.Success { Value: var binding })
            {
                Workspace.UpdateBinding(Session.ProjectId, binding);
            }
            else if (result is OperationResult<ProjectBinding>.Failed f)
            {
                await Notifications.ToastAsync(f.Message, ToastIntent.Error);
            }
        });
        await LoadAsync();
    }

    /// <summary>Step 1: one preview per remote and scope (service, then global) of the checked rows, applied in sequence.</summary>
    private async Task CopyAsync()
    {
        var checkedRows = _rows.Where(r => IsSelectable(r.Classification) && _checked.Contains((r.Remote, r.Key))).ToList();
        if (checkedRows.Count == 0)
        {
            return;
        }

        var binding = CurrentBinding;
        var result = await Runner.RunAsync($"Preview copy to {Environment.Name}", OperationKind.Read, async ct =>
        {
            List<PushPreview> previews = [];
            foreach (var remote in checkedRows.Select(r => r.Remote).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var appEnv = Remotes.Resolve(binding, Environment, remote);
                foreach (var global in new[] { false, true })
                {
                    var keys = checkedRows
                        .Where(r => r.Remote == remote && (r.Classification == MigrationClassification.GlobalCandidate) == global)
                        .Select(r => r.Key).ToList();
                    if (keys.Count > 0)
                    {
                        previews.Add(await Migration.PreviewCopyAsync(binding, appEnv, Environment, keys, global, ct));
                    }
                }
            }

            return previews;
        }, _cts.Token);
        if (result is OperationResult<List<PushPreview>>.Failed failed)
        {
            _applyError = failed.Message;
            return;
        }

        if (result is not OperationResult<List<PushPreview>>.Success { Value: var list })
        {
            return;
        }

        var applied = await ApplyAllAsync(list, null);
        if (applied is { } count)
        {
            _checked.Clear();
            await Notifications.ToastAsync($"Copied {count} {(count == 1 ? "setting" : "settings")} to App Configuration ({Environment.Name})", ToastIntent.Success);
        }

        await LoadAsync();
    }

    /// <summary>Step 2, separate and explicit: removes from every remote the keys App Configuration already holds.</summary>
    private async Task RemoveMigratedAsync()
    {
        var binding = CurrentBinding;
        var remotes = Rows(MigrationClassification.AlreadyThere).Select(r => r.Remote).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var result = await Runner.RunAsync($"Preview removal from App Settings ({Environment.Name})", OperationKind.Read, async ct =>
        {
            List<(PushPreview Preview, string Notice)> previews = [];
            foreach (var remote in remotes)
            {
                var appEnv = Remotes.Resolve(binding, Environment, remote);
                var app = Remotes.Options(binding, Environment.Name).FirstOrDefault(o => o.Name == remote)?.AppName ?? remote;
                previews.Add((await Migration.PreviewRemoveAsync(binding, appEnv, Environment, null, ct), $"Applying restarts {app}"));
            }

            return previews;
        }, _cts.Token);
        if (result is OperationResult<List<(PushPreview Preview, string Notice)>>.Failed failed)
        {
            _applyError = failed.Message;
            return;
        }

        if (result is not OperationResult<List<(PushPreview Preview, string Notice)>>.Success { Value: var list })
        {
            return;
        }

        var applied = await ApplyAllAsync([.. list.Select(p => p.Preview)], [.. list.Select(p => p.Notice)]);
        if (applied is { } count)
        {
            await Notifications.ToastAsync($"Removed {count} {(count == 1 ? "setting" : "settings")} from App Settings ({Environment.Name})", ToastIntent.Success);
        }

        await LoadAsync();
    }

    /// <summary>Where a migration preview writes: the app's App Settings (step 2) or App Configuration (step 1), named with the environment.</summary>
    private static string Target(PushPreview preview) => preview.Environment.Remote is { } remote
        ? $"App Settings of {remote.Name} ({preview.Environment.Name})"
        : $"App Configuration ({preview.Environment.Name})";

    /// <summary>
    /// The apply flow of each preview in order (summary dialog, global confirmation, typed name once for a protected environment,
    /// <see cref="ISyncWorkflowService.Check"/>). Null when cancelled or failed; else the number of applied changes.
    /// </summary>
    private async Task<int?> ApplyAllAsync(IReadOnlyList<PushPreview> previews, IReadOnlyList<string>? notices)
    {
        _applyError = null;
        var total = 0;
        var typed = false;
        for (var i = 0; i < previews.Count; i++)
        {
            var preview = previews[i];
            if (preview.Changes.Count == 0)
            {
                continue;
            }

            var notice = notices?[i];
            var target = Target(preview);
            var dialog = await Dialogs.ShowDialogAsync<ApplyDialog>(o =>
            {
                o.Header.Title = $"Apply to {target}";
                o.Parameters.Add(nameof(ApplyDialog.Environment), target);
                o.Parameters.Add(nameof(ApplyDialog.Changes), preview.Changes);
                o.Parameters.Add(nameof(ApplyDialog.TouchesGlobal), preview.Plan.TouchesGlobal);
                o.Parameters.Add(nameof(ApplyDialog.Notice), notice);
                o.Parameters.Add(nameof(ApplyDialog.ExistingSecrets), PlanRows.ExistingSecrets(preview.Plan));
            });
            if (dialog.Cancelled)
            {
                return null;
            }

            var count = preview.Changes.Count;
            if (Environment.IsProtected && !typed)
            {
                if (!await Dialogs.ConfirmTypedAsync($"Apply to {target}", $"Apply {count} {(count == 1 ? "change" : "changes")} to {target}?", Environment.Name))
                {
                    return null;
                }

                typed = true;
            }

            var confirmed = dialog.GetValue<ApplyDialogResult>();
            var confirmation = new ApplyConfirmation(Environment.IsProtected ? Environment.Name : null, confirmed.GlobalConfirmed, confirmed.ExistingSecretsConfirmed);
            if (Workflow.Check(preview, confirmation).Count > 0)
            {
                return null;
            }

            OperationResult<ApplyResult>? applied = null;
            await RunBusyAsync(async () =>
            {
                applied = await Runner.RunAsync($"Apply {count} {(count == 1 ? "change" : "changes")} to {Environment.Name}", OperationKind.Write,
                    ct => Workflow.ApplyAsync(preview, confirmation, ct), CancellationToken.None);
            });
            Session.Invalidate(InvalidationCause.RemoteWrite);
            switch (applied)
            {
                case OperationResult<ApplyResult>.Success { Value.Failed.Count: 0 } ok:
                    total += ok.Value.Applied;
                    break;
                case OperationResult<ApplyResult>.Success { Value: var partial }:
                    _applyError = $"{partial.Failed.Count} {(partial.Failed.Count == 1 ? "change" : "changes")} failed: {string.Join(", ", partial.Failed)} changed in Azure (412)";
                    return null;
                case OperationResult<ApplyResult>.Failed f:
                    _applyError = f.Message;
                    return null;
                default:
                    return null;
            }
        }

        return total;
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
        _cts.Cancel();
        _cts.Dispose();
    }
}
