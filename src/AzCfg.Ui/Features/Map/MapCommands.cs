using AzCfg.Ui.Application.State;
using AzCfg.Ui.Features.Platform;
using AzCfg.Ui.Shared;

namespace AzCfg.Ui.Features.Map;

/// <summary><c>map.open</c> opens (or activates) the environment map.</summary>
public sealed class MapCommands(WorkbenchNavigator navigator) : ICommandContributor
{
    public IEnumerable<UiCommand> Commands =>
    [
        new(CommandIds.MapOpen, "Open environment map", "Map", KeyBindings.ShortcutOf(CommandIds.MapOpen), () =>
        {
            navigator.OpenMap();
            return Task.CompletedTask;
        }),
    ];
}
