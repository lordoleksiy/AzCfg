using AzCfg.Ui.Application.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace AzCfg.Ui.Application.Layout;

public static class LayoutServices
{
    public static IServiceCollection AddLayoutServices(this IServiceCollection services) =>
        services.AddSingleton<ILayoutStore>(sp => new LayoutStore(sp.GetRequiredService<UiStatePaths>().Root));
}
