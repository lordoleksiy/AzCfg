using AzCfg.Core.Health;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Health;
using AzCfg.Ui.Application.Remotes;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Features.Sync;
using AzCfg.Ui.Shared;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

namespace AzCfg.Ui.Features.Problems;

public enum ProblemAction
{
    /// <summary>Open Browse with the finding's key selected.</summary>
    OpenKey,

    /// <summary>Open the Settings tab (project and git-ignore settings).</summary>
    OpenSettings,

    /// <summary>Copy the CLI fix command to the clipboard.</summary>
    CopyFix,

    /// <summary>Open the bind wizard of the project (conventions and local-target findings, ADR 0017 D7).</summary>
    Rebind,

    /// <summary>Open the project's Sync › Migrate view (a <c>MigrationCandidate</c> finding, ADR 0014 amendment 3).</summary>
    ReviewMigration,

    /// <summary>Compare the app's App Settings with App Configuration with the key selected (a <c>RemoteDrift</c> finding).</summary>
    Compare,
}

/// <summary>
/// The actions of a finding (FR-H1): a key opens Browse, target/binding findings open Settings, a binding that differs from the
/// conventions or a target the app does not load opens the bind wizard ("Rebind…", ADR 0017 D7), any other fix is copied.
/// </summary>
public sealed class ProblemActions(
    WorkbenchNavigator navigator,
    ProjectSessions sessions,
    WorkspaceState workspace,
    IRemoteService remotes,
    IJSRuntime js,
    INotificationService notifications,
    IBindingFlow binding)
{
    /// <summary>The main action of <paramref name="row"/>; null when nothing can be done from the UI.</summary>
    public static ProblemAction? PrimaryOf(ProblemRow row) => row switch
    {
        { Kind: HealthCheckKind.MigrationCandidate, Remote: { Length: > 0 } } => ProblemAction.ReviewMigration,
        { Kind: HealthCheckKind.RemoteDrift, Remote: { Length: > 0 }, Key: { Length: > 0 } } => ProblemAction.Compare,
        { Kind: HealthCheckKind.TargetNotConventional or HealthCheckKind.LocalTargetNotLoaded } => ProblemAction.Rebind,
        { Key: { Length: > 0 } } => ProblemAction.OpenKey,
        { Kind: HealthCheckKind.ValuesTargetNotIgnored or HealthCheckKind.BindingMismatch } => ProblemAction.OpenSettings,
        { Fix: { Length: > 0 } } => ProblemAction.CopyFix,
        _ => null,
    };

    /// <summary>True when the row also offers its fix command next to a different main action.</summary>
    public static bool HasCopyFix(ProblemRow row) => row.Fix is { Length: > 0 } && PrimaryOf(row) != ProblemAction.CopyFix;

    public async Task RunAsync(string projectId, ProblemRow row, ProblemAction action)
    {
        switch (action)
        {
            case ProblemAction.OpenKey when row.Key is { } key:
                navigator.OpenProject(projectId, SingleEnvironment(row.Environment), ProjectMode.Browse, key);
                break;
            case ProblemAction.ReviewMigration:
                navigator.OpenProject(projectId, SingleEnvironment(row.Environment), ProjectMode.Sync);
                sessions.GetOrCreate(projectId).SetSyncView(SyncView.Migrate);
                break;
            case ProblemAction.Compare when row is { Remote: { } remote, Key: { } driftKey }:
                Compare(projectId, row.Environment, remote, driftKey);
                break;
            case ProblemAction.Rebind:
                await binding.BindAsync(projectId);
                break;
            case ProblemAction.OpenSettings:
                navigator.OpenSettings();
                break;
            case ProblemAction.CopyFix when row.Fix is { } fix:
                await js.InvokeVoidAsync("navigator.clipboard.writeText", fix);
                await notifications.ToastAsync("Copied the fix command", ToastIntent.Info);
                break;
        }
    }

    private void Compare(string projectId, string? environment, string remote, string key)
    {
        if (workspace.FindProject(projectId)?.Binding is not { } binding
            || SingleEnvironment(environment) is not { } name
            || workspace.Environments?.Environments.FirstOrDefault(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)) is not { } env)
        {
            return;
        }

        navigator.OpenProject(projectId, env.Name);
        var session = sessions.GetOrCreate(projectId);
        session.SetComparison(new CompareSide.Environment(remotes.Resolve(binding, env, remote)), new CompareSide.Environment(env), null);
        session.Select(key);
        session.SetMode(ProjectMode.Compare);
    }

    /// <summary>A finding may name several environments ("stage, prod"); only a single name selects one, else the active one stays.</summary>
    private static string? SingleEnvironment(string? environment) =>
        environment is { Length: > 0 } && !environment.Contains(',') ? environment : null;
}
