using AzCfg.Core.Model;
using AzCfg.Ui.Application.Operations;
using AzCfg.Ui.Application.Remotes;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Features.Workspace;
using AzCfg.Ui.Shared;
using Microsoft.FluentUI.AspNetCore.Components;

namespace AzCfg.Ui.Features.Environments;

/// <summary>
/// "Add App Service / Function App…" (ADR 0014 amendment 3 rule 3): <see cref="BindAppDialog"/> picks the app, the environment and the
/// remote name; it is saved with <see cref="IRemoteService.SetLocationAsync"/> (a Write) and the workspace binding and the project's
/// session are refreshed like after a vault change. <see cref="RemoveAsync"/> unsets one environment of a remote.
/// </summary>
public sealed class RemoteBindingFlow(
    WorkspaceState workspace,
    ProjectSessions sessions,
    IRemoteService remotes,
    IOperationRunner runner,
    IDialogService dialogs,
    INotificationService notifications)
{
    /// <summary><c>true</c> when an app was bound; <c>false</c> when cancelled or failed (a toast says why).</summary>
    public async Task<bool> AddAsync(string projectId, string? selectedEnvironment = null)
    {
        if (workspace.FindProject(projectId) is not { Binding: { } binding } || workspace.Environments is not { Environments: { Count: > 0 } environments })
        {
            await notifications.ToastAsync("Bind the project and set up environments first", ToastIntent.Warning);
            return false;
        }

        var result = await dialogs.ShowDialogAsync<BindAppDialog>(o =>
        {
            o.Header.Title = "Add App Service / Function App";
            o.Width = "520px";
            o.Parameters.Add(nameof(BindAppDialog.Environments), environments);
            o.Parameters.Add(nameof(BindAppDialog.SelectedEnvironment), selectedEnvironment);
        });
        if (result.Cancelled || result.GetValue<BindAppChoice>() is not { } choice)
        {
            return false;
        }

        return await SaveAsync(projectId, binding, choice.Remote, choice.Environment, choice.App.Id, $"{choice.App.Name} is bound as ‘{choice.Remote}’ for {choice.Environment}");
    }

    /// <summary>Unsets the remote's resource for <paramref name="environment"/> (a remote left without environments is removed).</summary>
    public Task<bool> RemoveAsync(string projectId, string remote, string environment) =>
        workspace.FindProject(projectId) is { Binding: { } binding }
            ? SaveAsync(projectId, binding, remote, environment, null, $"‘{remote}’ is no longer bound for {environment}")
            : Task.FromResult(false);

    private async Task<bool> SaveAsync(string projectId, ProjectBinding binding, string remote, string environment, string? location, string done)
    {
        var result = await runner.RunAsync($"Save remote {remote}", OperationKind.Write, ct => remotes.SetLocationAsync(binding, remote, environment, location, ct), CancellationToken.None);
        switch (result)
        {
            case OperationResult<ProjectBinding>.Success success:
                workspace.UpdateBinding(projectId, success.Value);
                if (sessions.TryGet(projectId, out var session))
                {
                    if (location is null && string.Equals(session.SelectedRemote, remote, StringComparison.OrdinalIgnoreCase))
                    {
                        session.SetRemote(null);
                    }

                    session.Invalidate(InvalidationCause.Binding);
                }

                await notifications.ToastAsync(done, ToastIntent.Success);
                return true;
            case OperationResult<ProjectBinding>.Failed failed:
                await notifications.ToastAsync($"Could not save the remote: {failed.Message}", ToastIntent.Error);
                return false;
            default:
                return false;
        }
    }
}
