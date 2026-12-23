using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Features.Sync;
using Microsoft.FluentUI.AspNetCore.Components;

namespace AzCfg.Ui.Features.Compare;

/// <summary>
/// Promote / Transfer: opens Compare on a source and a target environment, where keys are copied one by one into the target's draft.
/// Opening it writes nothing. The environments are asked for unless the project already compares two of them in the background;
/// inside Compare it always asks, so the command can change the pair. Without a bound project a toast says how to open one.
/// </summary>
public sealed class PromoteFlow(WorkspaceState workspace, ProjectSessions sessions, WorkbenchNavigator navigator, IDialogService dialogs, INotificationService notifications)
{
    private IReadOnlyList<ConfigEnvironment> Environments => workspace.Environments?.Environments ?? [];

    /// <summary><c>true</c> when there are at least two environments.</summary>
    public bool CanRun => Environments.Count > 1;

    /// <summary>Opens Compare on the chosen environments; <c>false</c> when it cannot run or the person cancelled.</summary>
    public async Task<bool> RunAsync(string? projectId)
    {
        if (projectId is null || workspace.FindProject(projectId)?.Binding is not { } binding)
        {
            await notifications.ToastAsync("Open a project bound to a service first: Open project on the map, or select it in the explorer", ToastIntent.Info);
            return false;
        }

        var session = sessions.TryGet(projectId, out var existing) ? existing : null;
        if (CompareSides.TransferDefault(binding, Environments, session?.EnvironmentName) is not { } proposed)
        {
            return false;
        }

        var known = KnownPair(session);
        var choice = known is not null && session?.Mode != ProjectMode.Compare
            ? known
            : await AskAsync(known ?? new PromoteChoice(proposed.Source, proposed.Target));
        if (choice is null)
        {
            return false;
        }

        navigator.OpenProject(projectId);
        var opened = sessions.GetOrCreate(projectId);
        opened.SetComparison(new CompareSide.Environment(choice.Source), new CompareSide.Environment(choice.Target), null);
        opened.SetMode(ProjectMode.Compare);
        return true;
    }

    /// <summary>The two environments the session compares; null when a side is Local, an app or no longer in the profile.</summary>
    private PromoteChoice? KnownPair(ProjectSession? session) =>
        CompareSides.EditableEnvironment(session?.CompareLeft) is { } source && CompareSides.EditableEnvironment(session?.CompareRight) is { } target
        && source != target && Environments.Contains(source) && Environments.Contains(target)
            ? new PromoteChoice(source, target)
            : null;

    private async Task<PromoteChoice?> AskAsync(PromoteChoice initial)
    {
        var result = await dialogs.ShowDialogAsync<PromoteDialog>(o =>
        {
            o.Header.Title = "Promote / Transfer keys";
            o.Parameters.Add(nameof(PromoteDialog.Environments), Environments);
            o.Parameters.Add(nameof(PromoteDialog.Initial), initial);
        });
        return result.Cancelled ? null : result.GetValue<PromoteChoice>();
    }
}
