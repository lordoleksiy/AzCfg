using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Configuration;
using AzCfg.Ui.Application.Operations;
using AzCfg.Ui.Application.PlanReview;
using AzCfg.Ui.Application.Remotes;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Application.Sync;
using AzCfg.Ui.Components.Common;
using AzCfg.Ui.Components.KeyTree;
using AzCfg.Ui.Features.Browse;
using AzCfg.Ui.Features.Sync;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.FluentUI.AspNetCore.Components;

namespace AzCfg.Ui.Features.Compare;

/// <summary>
/// Compare mode of a project tab (§2.6, FR-C1…C4): two side pickers (Local or any environment), swap, "differences only", key
/// search, the key tree with a Result column or the JSON diff, and <see cref="CompareInspector"/>. The comparison is cached in
/// <see cref="ProjectSession.SetComparison"/> and reloaded whenever the session drops it (environment change, a write → Invalidate).
/// The pending edits (draft) of the right environment are shown next to its Azure values. A change of the selected environment resets the sides to <see cref="CompareSides.Default"/>. Secret values are never shown.
/// </summary>
public sealed partial class CompareView : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private (CompareSide Left, CompareSide Right)? _loading;
    private (CompareSide Left, CompareSide Right)? _failedFor;
    private OperationResult<ComparisonView>.Failed? _error;
    private string? _environment;
    private bool _differencesOnly = true;
    private KeyTreeModel<CompareRow>? _model;
    private (ComparisonView View, bool DifferencesOnly, string? Text)? _modelSource;
    private (string Key, ConfigEnvironment Env, string? Source)? _secretFor;
    private bool _link;
    private bool _planning;
    private bool _comparingSecrets;
    private RemoteDraft? _pendingFor;
    private IReadOnlyDictionary<DraftKey, PendingEdit?> _pending = new Dictionary<DraftKey, PendingEdit?>();

    [Inject] private ICompareService CompareService { get; set; } = default!;

    [Inject] private IRemoteService Remotes { get; set; } = default!;

    [Inject] private CompareCopier Copier { get; set; } = default!;

    [Inject] private IDraftService Drafts { get; set; } = default!;

    [Inject] private IOperationRunner Runner { get; set; } = default!;

    [Inject] private IPlanReviewOpener PlanReviews { get; set; } = default!;

    [Inject] private IDialogService Dialogs { get; set; } = default!;

    [Inject] private INotificationService Notifications { get; set; } = default!;

    [Inject] private WorkspaceState Workspace { get; set; } = default!;

    [Parameter, EditorRequired] public ProjectSession Session { get; set; } = default!;

    private ProjectBinding? Binding => Workspace.FindProject(Session.ProjectId)?.Binding;

    private IReadOnlyList<ConfigEnvironment> Environments => Workspace.Environments?.Environments ?? [];

    /// <summary>The session's sides, else the defaults; null when unbound or without environments.</summary>
    private (CompareSide Left, CompareSide Right)? Sides =>
        Session.CompareLeft is { } left && Session.CompareRight is { } right ? (left, right)
        : Binding is { } binding ? CompareSides.Default(binding, Environments, Session.EnvironmentName)
        : null;

    /// <summary>The right side when it is an App Configuration environment, the only kind that has a draft.</summary>
    private ConfigEnvironment? RightEnvironment => CompareSides.EditableEnvironment(Sides?.Right);

    protected override async Task OnInitializedAsync()
    {
        _environment = Session.EnvironmentName;
        Session.Changed += OnStateChanged;
        Workspace.Changed += OnStateChanged;
        await LoadIfNeededAsync();
    }

    private void OnStateChanged() => _ = InvokeAsync(RefreshAsync);

    private async Task RefreshAsync()
    {
        // Leaving Compare (e.g. Review of the right side): keep the sides for the way back and start no read.
        if (Session.Mode != ProjectMode.Compare)
        {
            return;
        }

        if (!string.Equals(Session.EnvironmentName, _environment, StringComparison.OrdinalIgnoreCase))
        {
            _environment = Session.EnvironmentName;
            if (Binding is { } binding && CompareSides.Default(binding, Environments, _environment) is { } defaults)
            {
                SetSides(defaults.Left, defaults.Right);
                return;
            }
        }

        await LoadIfNeededAsync();
        StateHasChanged();
    }

    private async Task LoadIfNeededAsync()
    {
        if (Session.Comparison is not null || Binding is not { } binding || Sides is not { } sides
            || sides is { Left: CompareSide.Local, Right: CompareSide.Local } || sides.Equals(_loading) || sides.Equals(_failedFor))
        {
            return;
        }

        _loading = sides;
        _error = null;
        var version = Session.ComparisonVersion;
        StateHasChanged();
        var result = await Runner.RunAsync($"Compare {CompareSides.Name(sides.Left)} ↔ {CompareSides.Name(sides.Right)}", OperationKind.Read,
            ct => CompareService.CompareAsync(binding, sides.Left, sides.Right, ct), _cts.Token);
        if (!sides.Equals(_loading))
        {
            return;
        }

        _loading = null;
        switch (result)
        {
            case OperationResult<ComparisonView>.Success success:
                if (!Session.TrySetComparison(sides.Left, sides.Right, success.Value, version))
                {
                    _loading = null;
                    await LoadIfNeededAsync();
                    return;
                }

                break;
            case OperationResult<ComparisonView>.Failed failed:
                _error = failed;
                _failedFor = sides;
                break;
        }

        StateHasChanged();
    }

    private Task RetryAsync()
    {
        _failedFor = null;
        return LoadIfNeededAsync();
    }

    private void SetSides(CompareSide left, CompareSide right)
    {
        _secretFor = null;
        _error = null;
        _failedFor = null;
        Session.SetComparison(left, right, null);
    }

    private void SetLeft(ChangeEventArgs e) => SetSides(Parse(e.Value), Sides!.Value.Right);

    private void SetRight(ChangeEventArgs e) => SetSides(Sides!.Value.Left, Parse(e.Value));

    private void Swap() => SetSides(Sides!.Value.Right, Sides!.Value.Left);

    private CompareSide Parse(object? value) => CompareSides.Parse(Binding, Environments, Remotes, value as string);

    /// <summary>Copies the plain value of the row's left side into the draft of the right environment (FR-C5).</summary>
    private async Task CopyToRightAsync(CompareRow row)
    {
        if (Binding is { } binding && Session.Comparison is { Right: CompareSide.Environment { Env.Remote: null } right } && row.Left is { IsSecret: false, Value: { } value, Scope: ConfigScope.Service }
            && await Copier.CopyAsync(Session, binding, right.Env, row.Key, value, _cts.Token))
        {
            Session.Select(row.Key);
        }
    }

    /// <summary>Opens the "set secret value" or "link existing" panel for the row's key in the right environment (service scope, secret on the left).</summary>
    private void OpenSecret(CompareRow row, bool link)
    {
        if (Session.Comparison is { Right: CompareSide.Environment { Env.Remote: null } right })
        {
            _secretFor = (row.Key, right.Env, row.Left?.SecretName);
            _link = link;
        }
    }

    private void CancelSecret() => _secretFor = null;

    private Task SetSecretAsync(SecretString value) =>
        EditSecretAsync((binding, env, key) => Copier.SetSecretAsync(Session, binding, env, key, value, _cts.Token));

    private Task LinkSecretAsync(string name) =>
        EditSecretAsync((binding, env, key) => Copier.LinkSecretAsync(Session, binding, env, key, name, _cts.Token));

    private async Task EditSecretAsync(Func<ProjectBinding, ConfigEnvironment, string, Task<bool>> edit)
    {
        if (Binding is { } binding && _secretFor is { } target && await edit(binding, target.Env, target.Key))
        {
            Session.Select(target.Key);
            CancelSecret();
        }
    }

    /// <summary>Makes the transfer plan of the two environments in memory (missing keys preselected, changed ones not) and opens it in the Review plan tab.</summary>
    private async Task PrepareTransferAsync()
    {
        if (_planning || Binding is not { } binding || Sides is not { } sides)
        {
            return;
        }

        _planning = true;
        try
        {
            if (await PlanReviews.OpenTransferAsync(binding, sides.Left, sides.Right, _cts.Token) is { } error)
            {
                await Notifications.ToastAsync($"Could not prepare the transfer: {error}", ToastIntent.Error);
            }
        }
        finally
        {
            _planning = false;
        }
    }

    /// <summary>
    /// Compares the values of the secrets of both environments (ADR 0024 D8). It says first that it reads the secrets; the result is
    /// <c>same</c>, <c>different</c> or <c>unreadable</c> per key, never a value.
    /// </summary>
    private async Task CompareSecretValuesAsync()
    {
        if (_comparingSecrets || Binding is not { } binding || Sides is not { } sides || ComparePair.Refusal(sides.Left, sides.Right) is not null)
        {
            return;
        }

        var (left, right) = (CompareSides.Name(sides.Left), CompareSides.Name(sides.Right));
        if (!await Dialogs.ConfirmAsync(
                "Compare secret values",
                $"This reads the secrets of {left} and {right} from their Key Vaults (it needs the permission to read secrets in both) and appears in the Key Vault logs. "
                + "The values are only compared; none is shown.",
                "Read and compare"))
        {
            return;
        }

        _comparingSecrets = true;
        StateHasChanged();
        try
        {
            var result = await Runner.RunAsync($"Compare secret values {left} ↔ {right}", OperationKind.Read,
                ct => CompareService.CompareAsync(binding, sides.Left, sides.Right, new CompareOptions(SecretValues: true), ct), _cts.Token);
            switch (result)
            {
                case OperationResult<ComparisonView>.Success success when Sides.Equals(sides):
                    Session.SetComparison(sides.Left, sides.Right, success.Value);
                    break;
                case OperationResult<ComparisonView>.Failed failed:
                    await Notifications.ToastAsync($"Could not compare the secret values: {failed.Message}", ToastIntent.Error);
                    break;
            }
        }
        finally
        {
            _comparingSecrets = false;
        }
    }

    private void ToggleDifferences() => _differencesOnly = !_differencesOnly;

    private void Search(ChangeEventArgs e) => Session.SetFilter(Session.Filter with { Text = e.Value as string });

    private void ClearOnEscape(KeyboardEventArgs e)
    {
        if (e.Key == "Escape")
        {
            Session.SetFilter(Session.Filter with { Text = null });
        }
    }

    private void OpenInBrowse(string key)
    {
        Session.Select(key);
        Session.SetMode(ProjectMode.Browse);
    }

    private KeyTreeModel<CompareRow> Model(ComparisonView view)
    {
        var source = (view, _differencesOnly, Session.Filter.Text);
        if (_model is null || !source.Equals(_modelSource))
        {
            var rows = view.Rows.Where(r => (!_differencesOnly || IsDifference(r)) && Matches(r, Session.Filter.Text));
            _model = new KeyTreeModel<CompareRow>(rows, r => r.Key, IsDifference, initiallyExpanded: true);
            _modelSource = source;
        }

        return _model;
    }

    /// <summary>A key that is not equal, or one whose secret values differ or could not be read (after <i>Compare secret values</i>, ADR 0024 D8).</summary>
    private static bool IsDifference(CompareRow row) =>
        row.Result != CompareResult.Same || row.SecretValues is SecretValueComparison.Different or SecretValueComparison.Unreadable;

    /// <summary>Equal keys that match the filter but are hidden by "differences only"; 0 without a filter.</summary>
    private int HiddenEqual(ComparisonView view) =>
        _differencesOnly && !string.IsNullOrEmpty(Session.Filter.Text)
            ? view.Rows.Count(r => !IsDifference(r) && Matches(r, Session.Filter.Text))
            : 0;

    /// <summary>The pending edit of the row's key in the draft of the right environment: the service key, else the global key the row shows.</summary>
    private PendingEdit? PendingOf(CompareRow? row)
    {
        var draft = RightEnvironment is { } env ? Session.DraftFor(env.Name) : null;
        if (!ReferenceEquals(draft, _pendingFor))
        {
            _pendingFor = draft;
            _pending = draft is null
                ? new Dictionary<DraftKey, PendingEdit?>()
                : Drafts.PendingKeys(draft).ToDictionary(k => k, k => PendingEdit.Describe(draft, k));
        }

        if (row is null)
        {
            return null;
        }

        return _pending.GetValueOrDefault(new DraftKey(ConfigScope.Service, row.Key))
            ?? (row.Right is { Scope: ConfigScope.Service } ? null : _pending.GetValueOrDefault(new DraftKey(ConfigScope.Global, row.Key)));
    }

    /// <summary>Key, or a plain value of either side; secrets never match by value.</summary>
    private static bool Matches(CompareRow row, string? text) =>
        string.IsNullOrEmpty(text)
        || row.Key.Contains(text, StringComparison.OrdinalIgnoreCase)
        || PlainValue(row.Left)?.Contains(text, StringComparison.OrdinalIgnoreCase) == true
        || PlainValue(row.Right)?.Contains(text, StringComparison.OrdinalIgnoreCase) == true;

    private static string? PlainValue(CompareCell? cell) => cell is { IsSecret: false } ? cell.Value : null;

    private CompareRow? SelectedRow(ComparisonView view) => view.Rows.FirstOrDefault(r => r.Key == Session.SelectedKey);

    private static string Counts(ComparisonView view) =>
        $"{view.Rows.Count(r => r.Result == CompareResult.Different)} different · {view.Rows.Count(r => r.Result == CompareResult.OnlyLeft)} only left · "
        + $"{view.Rows.Count(r => r.Result == CompareResult.OnlyRight)} only right";

    private static string Glyph(CompareResult result) => result switch
    {
        CompareResult.Same => "=",
        CompareResult.Different => "≠",
        CompareResult.OnlyLeft => "←",
        _ => "→",
    };

    private static string ResultClass(CompareResult result) => result switch
    {
        CompareResult.Same => "same",
        CompareResult.Different => "different",
        CompareResult.OnlyLeft => "only-left",
        _ => "only-right",
    };

    public void Dispose()
    {
        Session.Changed -= OnStateChanged;
        Workspace.Changed -= OnStateChanged;
        _cts.Cancel();
        _cts.Dispose();
    }
}
