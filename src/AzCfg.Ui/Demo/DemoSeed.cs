using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Core.Remotes;
using AzCfg.Core.Sync;
using AzCfg.Core.UseCases;
using AzCfg.Infrastructure.InMemory;
using AzCfg.Ui.Application.Workspace;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AzCfg.Ui.Demo;

/// <summary>
/// Fills the demo world once at startup (AD-12): writes the <see cref="SampleWorkspace"/>, populates <see cref="DemoAzure"/>
/// and, for <see cref="DemoVariant.Full"/>, saves the profile, binds <c>Orders.Api</c>, pulls <c>dev</c>, applies two local
/// edits, one remote change and one conflict; binds <c>Storefront.Web</c> with its values in the tracked <c>appsettings.json</c>
/// (secrets in user-secrets) and pulls <c>dev</c>; binds <c>Orders.Functions</c> to <c>local.settings.json</c> (not pulled: the demo
/// folder is no git repository, so the file is not safe for secrets); binds the apps of <see cref="DemoAzure"/> as remotes
/// (<c>func</c> of <c>Orders.Functions</c> with the Keep pattern <c>ServiceBus:*</c>, <c>web</c> of <c>Storefront.Web</c>; both for <c>dev</c>);
/// and registers the workspace. Nothing leaves the in-memory
/// world and the demo folder.
/// </summary>
public sealed class DemoSeed(InMemoryWorld world, DemoLocation location, DemoVariant variant, IServiceProvider services, ILogger<DemoSeed> logger)
{
    private readonly object _gate = new();
    private Task? _seeded;

    /// <summary>Seeds on the first call; later calls return the same task (the first call's token governs the run).</summary>
    public Task RunAsync(CancellationToken ct)
    {
        lock (_gate)
        {
            return _seeded ??= SeedAsync(ct);
        }
    }

    private async Task SeedAsync(CancellationToken ct)
    {
        SampleWorkspace.Write(location.Workspace);
        var apps = DemoAzure.Populate(world);
        if (variant == DemoVariant.Full)
        {
            await SeedFullAsync(apps, ct);
        }

        logger.LogInformation("Demo workspace ({Variant}) seeded at {Path}", variant, location.Workspace);
    }

    private async Task SeedFullAsync(DemoApps apps, CancellationToken ct)
    {
        var profile = new UserProfile(DemoAzure.Environments, EnvironmentMode.StorePerEnvironment);
        await world.State.SaveProfileAsync(profile, ct);
        var dev = services.GetRequiredService<IEnvironmentResolver>().Resolve(profile).Single(e => e.Name == "dev");
        var csproj = SampleWorkspace.OrdersApiCsproj(location.Workspace);
        var values = new LocalTargetBinding(LocalTargetKind.AppSettingsLocal, csproj, LocalFileFormat.NestedJson);
        var secrets = new LocalTargetBinding(LocalTargetKind.UserSecrets, csproj, LocalFileFormat.NestedJson);
        var vaults = DemoAzure.Environments.ToDictionary(e => e.Name, e => DemoAzure.VaultUri(e.Name));
        var binding = new ProjectBinding(Path.GetDirectoryName(csproj)!, DemoAzure.Service, values, secrets, vaults);
        await world.State.SaveBindingAsync(binding, ct);
        await services.GetRequiredService<ISyncService>().PullAsync(binding, dev, new PullOptions(ConfirmUnmanaged: true), null, ct);
        await EditLocalValuesAsync(values, ct);
        await PatchAsync(secrets, new LocalPatch([new("Cache:Ttl", "demo-30")], []), ct); // ADR 0020: a key in both local files = a duplicate
        var store = DemoAzure.StoreUri("dev").ToString();
        world.AppConfig.Set(store, "orders:Payments:Timeout", "45");
        world.AppConfig.Set(store, "orders:Orders:MaxItemsPerOrder", "150");
        await SeedStorefrontAsync(dev, vaults, apps, ct);
        await SeedFunctionsAsync(vaults, apps, ct);
        if (services.GetService<IWorkspaceRegistry>() is { } registry)
        {
            await registry.AddOrTouchAsync(location.Workspace, ct);
        }
    }

    /// <summary>A web project with its App Configuration values in the tracked <c>appsettings.json</c> (ADR 0017 D1), pulled from dev.</summary>
    private async Task SeedStorefrontAsync(ConfigEnvironment dev, Dictionary<string, Uri> vaults, DemoApps apps, CancellationToken ct)
    {
        var csproj = SampleWorkspace.StorefrontCsproj(location.Workspace);
        var values = new LocalTargetBinding(LocalTargetKind.AppSettings, csproj, LocalFileFormat.NestedJson);
        var secrets = new LocalTargetBinding(LocalTargetKind.UserSecrets, csproj, LocalFileFormat.NestedJson);
        var binding = new ProjectBinding(Path.GetDirectoryName(csproj)!, DemoAzure.StorefrontService, values, secrets, vaults)
        {
            Remotes = [Remote(DemoAzure.WebRemote, apps.StorefrontWebId)],
        };
        await world.State.SaveBindingAsync(binding, ct);
        await services.GetRequiredService<ISyncService>().PullAsync(binding, dev, new PullOptions(ConfirmUnmanaged: true), null, ct);
        await PatchAsync(values, new LocalPatch([new("Storefront:PageSize", "24")], []), ct); // overridden by appsettings.Development.json (ADR 0020 D1)
    }

    /// <summary>A Function App bound by convention: values and secrets in <c>local.settings.json</c> (ADR 0017 D7).</summary>
    private async Task SeedFunctionsAsync(Dictionary<string, Uri> vaults, DemoApps apps, CancellationToken ct)
    {
        var csproj = SampleWorkspace.FunctionsCsproj(location.Workspace);
        var target = new LocalTargetBinding(LocalTargetKind.LocalSettings, csproj, LocalFileFormat.FlatDictionary);
        await world.State.SaveBindingAsync(
            new ProjectBinding(Path.GetDirectoryName(csproj)!, DemoAzure.Service, target, target, vaults)
            {
                Remotes = [Remote(DemoAzure.FunctionsRemote, apps.OrdersFunctionsId, keep: ["ServiceBus:*"])],
            },
            ct);
    }

    /// <summary>A remote bound for <c>dev</c> only (ADR 0014 amendment 2).</summary>
    private static RemoteBinding Remote(string name, string resourceId, IReadOnlyList<string>? keep = null) =>
        new(name, RemoteKind.AppServiceSettings, new Dictionary<string, RemoteLocation> { ["dev"] = RemoteResolver.ParseLocation(resourceId) }, keep);

    private Task EditLocalValuesAsync(LocalTargetBinding values, CancellationToken ct) =>
        PatchAsync(values, new LocalPatch(
            [new("Cache:Ttl", "60"), new("Orders:MaxItemsPerOrder", "250"), new("Features:LocalOnly:Enabled", "true")], []), ct);

    private Task PatchAsync(LocalTargetBinding binding, LocalPatch patch, CancellationToken ct) =>
        DemoLocalPatch.ApplyAsync(services.GetServices<ILocalTarget>().First(t => t.Kind == binding.Kind), binding, patch, ct);
}
