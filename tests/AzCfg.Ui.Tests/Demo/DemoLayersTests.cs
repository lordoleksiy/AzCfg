using AzCfg.Core.Abstractions;
using AzCfg.Core.Layers;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Demo;
using Microsoft.Extensions.DependencyInjection;

namespace AzCfg.Ui.Tests.Demo;

/// <summary>S2c (ADR 0017): the demo's web project with values in appsettings.json, the Functions project and the demo layers.</summary>
[Collection("Demo")]
public sealed class DemoLayersTests
{
    private static string StorefrontFolder(DemoApp demo) => Path.Combine(demo.Location.Workspace, "src", "Storefront.Web");

    private static async Task<ProjectBinding> StorefrontAsync(DemoApp demo) =>
        (await demo.World.State.LoadBindingAsync(StorefrontFolder(demo), CancellationToken.None))!;

    [Fact]
    public async Task Full_Storefront_IsBoundToAppSettingsJson_PulledValuesKeepFrameworkDefaults_NoSecretInTheFile()
    {
        await using var demo = await DemoApp.StartAsync("--demo");
        var binding = await StorefrontAsync(demo);

        Assert.Equal(LocalTargetKind.AppSettings, binding.ValuesTarget.Kind);
        Assert.Equal(LocalTargetKind.UserSecrets, binding.SecretsTarget.Kind);
        Assert.Equal("dev", binding.ActiveEnvironment);
        var file = await File.ReadAllTextAsync(Path.Combine(StorefrontFolder(demo), "appsettings.json"));
        Assert.Contains("AllowedHosts", file);
        Assert.Contains("\"Title\"", file);
        var secrets = await demo.World.UserSecrets.ReadAsync(binding.SecretsTarget, CancellationToken.None);
        var secret = Assert.Single(secrets);
        Assert.Equal("Search:ApiKey", secret.Key);
        Assert.DoesNotContain(secret.Value, file);
        Assert.DoesNotContain("ApiKey", file);
    }

    [Fact]
    public async Task Full_Functions_IsBoundToLocalSettingsForValuesAndSecrets()
    {
        await using var demo = await DemoApp.StartAsync("--demo");
        var binding = (await demo.World.State.LoadBindingAsync(Path.Combine(demo.Location.Workspace, "src", "Orders.Functions"), CancellationToken.None))!;

        Assert.Equal(LocalTargetKind.LocalSettings, binding.ValuesTarget.Kind);
        Assert.Equal(binding.ValuesTarget, binding.SecretsTarget);
    }

    [Fact]
    public async Task DemoLayers_Storefront_Development_OrdersFilesAndPicksTheWinner()
    {
        await using var demo = await DemoApp.StartAsync("--demo");
        var service = demo.Services.GetRequiredService<IConfigLayersService>();
        Assert.IsType<DemoConfigLayersService>(service);

        var layers = await service.GetAsync(await StorefrontAsync(demo), "Development", CancellationToken.None);

        Assert.Equal(
            [(ConfigLayerKind.AppSettings, "appsettings.json", true), (ConfigLayerKind.AppSettingsEnvironment, "appsettings.Development.json", false), (ConfigLayerKind.UserSecrets, "secrets.json", true)],
            layers.Layers.Select(l => (l.Kind, l.FileName, l.IsBound)));
        var pageSize = layers.Keys.Single(k => k.Key == "Storefront:PageSize");
        Assert.Equal(1, pageSize.WinnerLayerIndex);
        Assert.Equal(new StateValue.Plain("12"), pageSize.Values[^1].Value);
        Assert.Equal(AzureRelation.Differs, pageSize.Relation);
        var hosts = layers.Keys.Single(k => k.Key == "AllowedHosts");
        Assert.Equal(AzureRelation.MissingInAzure, hosts.Relation);
        var apiKey = layers.Keys.Single(k => k.Key == "Search:ApiKey");
        Assert.IsType<StateValue.Secret>(apiKey.Values.Single().Value);
        Assert.Equal(AzureRelation.Same, apiKey.Relation);
    }

    [Fact]
    public async Task DemoLayers_Production_SkipsUserSecretsAndMissingEnvironmentFile()
    {
        await using var demo = await DemoApp.StartAsync("--demo");
        var service = demo.Services.GetRequiredService<IConfigLayersService>();

        var layers = await service.GetAsync(await StorefrontAsync(demo), "Production", CancellationToken.None);

        Assert.Equal(["appsettings.json"], layers.Layers.Select(l => l.FileName));
        Assert.Equal(AzureRelation.MissingLocally, layers.Keys.Single(k => k.Key == "Search:ApiKey").Relation);
    }

    [Fact]
    public async Task Demo_RegistersTheDemoProbe_AndAnAppSettingsTarget()
    {
        await using var demo = await DemoApp.StartAsync("--demo=empty");

        Assert.IsType<DemoProjectSourceProbe>(demo.Services.GetRequiredService<IProjectSourceProbe>());
        Assert.Contains(demo.Services.GetServices<ILocalTarget>(), t => t.Kind == LocalTargetKind.AppSettings);
    }
}
