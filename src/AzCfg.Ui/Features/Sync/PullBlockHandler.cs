using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Components.Common;
using Microsoft.FluentUI.AspNetCore.Components;

namespace AzCfg.Ui.Features.Sync;

/// <summary>
/// The ADR 0017 D5 block reasons shared by every pull of the UI (Make active / Pull all, Pull selected): a protected
/// environment that would change a tracked <c>appsettings*.json</c> asks for the typed environment name <b>once</b>; a file that
/// cannot be patched in place shows the reason and is never retried. Local changes are left to the caller.
/// </summary>
public sealed class PullBlockHandler(IDialogService dialogs, INotificationService notifications)
{
    /// <summary>
    /// For a pull blocked by <see cref="PullBlockReason.EnvironmentNotConfirmed"/> <see cref="PullBlockReason.TargetNotPatchable"/> or <see cref="PullBlockReason.UnmanagedLocalKeys"/>
    /// (a confirmation listing the keys, ADR 0013 amendment 2): the options to retry with, or <c>null</c> to stop (cancelled, already confirmed, not patchable). <see cref="Handles"/> says
    /// whether a result is one of these.
    /// </summary>
    public async Task<PullOptions?> RetryOptionsAsync(PullResult blocked, PullOptions current, ConfigEnvironment env)
    {
        ArgumentNullException.ThrowIfNull(blocked);
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(env);

        switch (blocked.BlockReason)
        {
            case PullBlockReason.EnvironmentNotConfirmed when current.ConfirmedEnvironment is null:
                return await dialogs.ConfirmTypedAsync(
                    $"Pull {env.Name}",
                    $"{env.Name} is protected and this pull changes a git-tracked appsettings file. Type the environment name to continue.",
                    env.Name)
                    ? current with { ConfirmedEnvironment = env.Name }
                    : null;
            case PullBlockReason.EnvironmentNotConfirmed:
                await notifications.ToastAsync($"Pull of {env.Name} is still blocked: the environment was not confirmed", ToastIntent.Error);
                return null;
            case PullBlockReason.UnmanagedLocalKeys when !current.ConfirmUnmanaged:
                return await dialogs.ConfirmAsync($"Pull {env.Name}", UnmanagedMessage(blocked.LocalChanges, env), "Continue")
                    ? current with { ConfirmUnmanaged = true }
                    : null;
            case PullBlockReason.UnmanagedLocalKeys:
                await notifications.ToastAsync($"Pull of {env.Name} is still blocked by local keys", ToastIntent.Error);
                return null;
            case PullBlockReason.TargetNotPatchable:
                await notifications.ToastAsync(
                    $"Pull of {env.Name} was not written: {blocked.BlockDetail ?? "a local file cannot be updated in place"}",
                    ToastIntent.Error);
                return null;
            default:
                return null;
        }
    }

    /// <summary><c>true</c> for a blocked result this handler decides (not local changes).</summary>
    public static bool Handles(PullResult result) =>
        result is { Blocked: true, BlockReason: PullBlockReason.EnvironmentNotConfirmed or PullBlockReason.TargetNotPatchable or PullBlockReason.UnmanagedLocalKeys };

    private static string UnmanagedMessage(IReadOnlyList<string> keys, ConfigEnvironment env)
    {
        const int shown = 10;
        var list = string.Join(", ", keys.Take(shown)) + (keys.Count > shown ? $" and {keys.Count - shown} more" : "");
        return $"{keys.Count} local {(keys.Count == 1 ? "key" : "keys")} azcfg never wrote would be removed or changed by {env.Name}: {list}.";
    }
}
