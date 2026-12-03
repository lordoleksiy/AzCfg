using AzCfg.Core.Model;
using AzCfg.Core.Remotes;
using AzCfg.Core.UseCases;
using AzCfg.Infrastructure;
using AzCfg.Infrastructure.InMemory;
using AzCfg.Ui.Application.Remotes;
using AzCfg.Ui.Application.Sync;
using Microsoft.Extensions.DependencyInjection;

namespace AzCfg.Ui.Tests.Application.Remotes;

/// <summary>
/// Two projects (<c>orders</c>, <c>billing</c>) over the in-memory world, each with a Function App remote <c>func</c> bound for
/// <c>dev</c> (<see cref="OrdersApp"/>, <see cref="BillingApp"/>); profile with <c>dev</c> (and protected <c>prod</c> when asked).
/// </summary>
internal sealed class RemoteWorld
{
    public const string Store = "https://appcs-dev.azconfig.io";
    public const string Vault = "https://kv-dev.vault.azure.net";

    private readonly ServiceProvider _services;

    public RemoteWorld(bool isProtected = false)
    {
        World = new InMemoryWorld();
        _services = new ServiceCollection().AddAzCfg().AddAzCfgInMemory(World).AddSyncServices().AddRemoteServices().BuildServiceProvider();
        Env = new ConfigEnvironment("dev", new Uri(Store), null, isProtected);
        World.State.SaveProfileAsync(new UserProfile([Env], EnvironmentMode.StorePerEnvironment), CancellationToken.None).GetAwaiter().GetResult();
        OrdersApp = World.Discovery.AddApp("orders-func-dev", "orders-func-dev.azurewebsites.net");
        BillingApp = World.Discovery.AddApp("billing-func-dev", "billing-func-dev.azurewebsites.net");
        Orders = Project("C:/src/Orders", "orders", OrdersApp);
        Billing = Project("C:/src/Billing", "billing", BillingApp);
    }

    public InMemoryWorld World { get; }

    public ConfigEnvironment Env { get; }

    public string OrdersApp { get; }

    public string BillingApp { get; }

    public ProjectBinding Orders { get; }

    public ProjectBinding Billing { get; }

    public IRemoteService Remotes => _services.GetRequiredService<IRemoteService>();

    public IMigrationWorkflowService Migration => _services.GetRequiredService<IMigrationWorkflowService>();

    public ISyncWorkflowService Workflow => _services.GetRequiredService<ISyncWorkflowService>();

    public CancellationToken Ct => CancellationToken.None;

    /// <summary><c>dev</c> resolved to the <c>func</c> remote of <paramref name="binding"/>.</summary>
    public ConfigEnvironment AppEnv(ProjectBinding binding) => RemoteResolver.Resolve(Env, binding, "func");

    public void SeedAppConfig(string key, string value) => World.AppConfig.Set(Store, key, value);

    public void SeedApp(string app, IReadOnlyDictionary<string, string> settings) => World.AppSettings.Seed(app, settings);

    public IReadOnlyDictionary<string, string> AppSettings(string app) => World.AppSettings.ReadAsync(app, null, Ct).GetAwaiter().GetResult().Settings;

    private ProjectBinding Project(string repo, string service, string app)
    {
        var target = new LocalTargetBinding(LocalTargetKind.UserSecrets, $"{repo}/P.csproj", LocalFileFormat.NestedJson);
        var remote = new RemoteBinding("func", RemoteKind.AppServiceSettings, new Dictionary<string, RemoteLocation> { ["dev"] = RemoteResolver.ParseLocation(app) });
        var binding = new ProjectBinding(repo, service, target, target, new Dictionary<string, Uri> { ["dev"] = new(Vault) }, Remotes: [remote]);
        World.State.SaveBindingAsync(binding, CancellationToken.None).GetAwaiter().GetResult();
        return binding;
    }
}
