using AzCfg.Core.Environments;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Operations;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Application.Sync;
using AzCfg.Ui.Components.Common;
using AzCfg.Ui.Shared;
using Microsoft.FluentUI.AspNetCore.Components;

namespace AzCfg.Ui.Features.Sync;

/// <summary>
/// Make active (= <c>azcfg use</c>, FR-S6) and Pull all. Before anything is written: a pull without a snapshot that would remove or change local keys is
/// blocked by Core and asks for confirmation listing them (G20, ADR 0013 amendment 2), a protected environment warns that its secrets go to local files (AD-7). A pull
/// blocked by local changes writes nothing and asks: Push first (opens Sync › Push), Discard local changes (force) or Cancel.
/// ADR 0017 D5: a pull blocked because a protected environment would change a tracked <c>appsettings*.json</c> asks for the typed
/// environment name once and retries with it; a file that cannot be patched in place shows the reason and is never retried.
/// After a pull the binding's active environment is updated in <see cref="WorkspaceState"/> and the project's views are invalidated.
/// </summary>
public sealed class ActivationFlow(
    WorkspaceState workspace,
    ProjectSessions sessions,
    WorkbenchNavigator navigator,
    ISyncWorkflowService sync,
    IOperationRunner runner,
    IDialogService dialogs,
    INotificationService notifications,
    PullBlockHandler blocks) : IActivationFlow
{
    public Task<bool> MakeActiveAsync(string projectId, ConfigEnvironment environment) => PullAsync(projectId, environment, true);

    /// <summary>Pulls every key of the (active) environment with the guards of <see cref="MakeActiveAsync"/>.</summary>
    public Task<bool> PullAllAsync(string projectId, ConfigEnvironment environment) => PullAsync(projectId, environment, false);

    /// <summary>The warning before pulling from a protected environment (AD-7); <c>true</c> for any other environment.</summary>
    public async Task<bool> ConfirmProtectedPullAsync(ConfigEnvironment environment) =>
        !environment.IsProtected
        || await dialogs.ConfirmAsync($"Pull {environment.Name}", $"Secrets of {environment.Name} will be written to local files.", "Continue");

    private async Task<bool> PullAsync(string projectId, ConfigEnvironment env, bool activate)
    {
        if (workspace.FindProject(projectId)?.Binding is not { } binding)
        {
            await notifications.ToastAsync("Bind this project to a service first", ToastIntent.Warning);
            return false;
        }

        if (!await ConfirmProtectedPullAsync(env))
        {
            return false;
        }

        var options = new PullOptions();
        while (true)
        {
            var current = options;
            var result = await runner.RunAsync($"Pull {env.Name}", OperationKind.Write, ct => sync.PullAsync(binding, env, current, ct), CancellationToken.None);
            switch (result)
            {
                case OperationResult<PullResult>.Success { Value: var handled } when PullBlockHandler.Handles(handled):
                    if (await blocks.RetryOptionsAsync(handled, current, env) is not { } retry)
                    {
                        return false;
                    }

                    options = retry;
                    continue;
                case OperationResult<PullResult>.Success { Value.Blocked: true } blocked:
                    if (current.Force)
                    {
                        await notifications.ToastAsync($"Pull of {env.Name} is still blocked", ToastIntent.Error);
                        return false;
                    }

                    var choice = await AskBlockedAsync(blocked.Value.LocalChanges);
                    if (choice == BlockedPullChoice.PushFirst)
                    {
                        OpenPush(projectId, binding);
                    }

                    if (choice != BlockedPullChoice.Discard)
                    {
                        return false;
                    }

                    options = current with { Force = true };
                    continue;
                case OperationResult<PullResult>.Success { Value: var pulled }:
                    workspace.UpdateBinding(projectId, binding with { ActiveEnvironment = env.Name });
                    if (sessions.TryGet(projectId, out var session))
                    {
                        session.Invalidate(InvalidationCause.Binding);
                    }

                    var written = $"{pulled.ValuesWritten} values, {pulled.SecretsWritten} secrets written";
                    await notifications.ToastAsync(activate ? $"{env.Name} is active: {written}" : $"Pulled {env.Name}: {written}", ToastIntent.Success);
                    return true;
                case OperationResult<PullResult>.Failed failed:
                    await notifications.ToastAsync($"Pull of {env.Name} failed: {failed.Message}", ToastIntent.Error);
                    return false;
                default:
                    return false;
            }
        }
    }

    private async Task<BlockedPullChoice> AskBlockedAsync(IReadOnlyList<string> keys)
    {
        var result = await dialogs.ShowDialogAsync<BlockedPullDialog>(o =>
        {
            o.Header.Title = "Local changes would be overwritten";
            o.Parameters.Add(nameof(BlockedPullDialog.Keys), keys);
        });
        return result.Cancelled ? BlockedPullChoice.Cancel : result.GetValue<BlockedPullChoice>();
    }

    private void OpenPush(string projectId, ProjectBinding binding)
    {
        navigator.OpenProject(projectId, binding.ActiveEnvironment, ProjectMode.Sync);
        sessions.GetOrCreate(projectId).SetSyncView(SyncView.Push);
    }
}
