using AzCfg.Ui.Application.State;
using AzCfg.Ui.Application.Workspace;
using AzCfg.Ui.Shared;
using Microsoft.FluentUI.AspNetCore.Components;

namespace AzCfg.Ui.Features.Sync;

/// <summary>
/// The Sync feature's <see cref="IBasketFlow"/> (ADR 0021 D3): Push and Pull lanes only for the project's active environment (AD-8),
/// Edits for any environment; the keys go into the session's basket and a toast says so.
/// </summary>
public sealed class SyncBasketFlow(ProjectSessions sessions, WorkspaceState workspace, INotificationService notifications) : IBasketFlow
{
    public async Task<bool> AddAsync(string projectId, string environment, SyncLane lane, IReadOnlyCollection<string> keys)
    {
        if (keys.Count == 0)
        {
            return false;
        }

        var binding = workspace.FindProject(projectId)?.Binding;
        if (lane != SyncLane.Edits && (binding is null || !string.Equals(binding.ActiveEnvironment, environment, StringComparison.OrdinalIgnoreCase)))
        {
            await notifications.ToastAsync($"{environment} is not the active environment; push and pull work only on the active one.", ToastIntent.Warning);
            return false;
        }

        sessions.GetOrCreate(projectId).AddToBasket(environment, lane, keys);
        var what = keys.Count == 1 ? keys.First() : $"{keys.Count} keys";
        await notifications.ToastAsync($"Added {what} to the {LaneText(lane)} basket of {environment}", ToastIntent.Success);
        return true;
    }

    public static string LaneText(SyncLane lane) => lane switch
    {
        SyncLane.Push => "push",
        SyncLane.Pull => "pull",
        _ => "edits",
    };
}
