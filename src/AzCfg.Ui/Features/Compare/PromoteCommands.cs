using AzCfg.Ui.Application.State;
using AzCfg.Ui.Features.Platform;
using AzCfg.Ui.Features.Workspace;
using AzCfg.Ui.Shared;

namespace AzCfg.Ui.Features.Compare;

/// <summary>Promote / Transfer for the project of the active tab, else the one selected in the explorer.</summary>
public sealed class PromoteCommands(PromoteFlow flow, TabsState tabs, WorkspaceState workspace) : ICommandContributor
{
    public IEnumerable<UiCommand> Commands =>
    [
        new(CommandIds.Promote, "Promote / Transfer keys to another environment…", "Project", KeyBindings.ShortcutOf(CommandIds.Promote), RunAsync,
            () => flow.CanRun),
    ];

    private Task RunAsync() => flow.RunAsync(ActiveProject.IdOf(tabs, workspace));
}
