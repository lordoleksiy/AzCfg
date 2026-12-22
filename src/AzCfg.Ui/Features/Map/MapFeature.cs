using AzCfg.Ui.Application.State;
using AzCfg.Ui.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace AzCfg.Ui.Features.Map;

public static class MapFeature
{
    /// <summary>The environment map tab (ADR 0023 D9) and the "Open environment map" command.</summary>
    public static IServiceCollection AddMapFeature(this IServiceCollection services) =>
        services
            .AddTab(TabKind.Map, typeof(MapTab))
            .AddCommands<MapCommands>();
}
