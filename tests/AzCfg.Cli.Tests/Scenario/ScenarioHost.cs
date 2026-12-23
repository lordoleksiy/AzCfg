using AzCfg.Core.Abstractions;
using AzCfg.Core.Environments;
using AzCfg.Core.Health;
using AzCfg.Core.Layers;
using AzCfg.Core.Map;
using AzCfg.Core.Model;
using AzCfg.Core.Plans;
using AzCfg.Core.Remotes;
using AzCfg.Core.Security;
using AzCfg.Core.UseCases;
using AzCfg.Infrastructure.Azure;
using AzCfg.Infrastructure.InMemory;
using Microsoft.Extensions.DependencyInjection;
using Spectre.Console;
using Spectre.Console.Cli;

namespace AzCfg.Cli.Tests.Scenario;

/// <summary>
/// Runs <c>azcfg</c> commands through the production command tree (<see cref="CliApp.Configure"/>) and the real Core services,
/// wired like <c>AddAzCfg()</c> but with in-memory edges: App Configuration, Key Vault, user state, the local user-secrets file,
/// project detection (one project <c>Orders</c> at <c>&lt;repo&gt;/Orders/Orders.csproj</c>) and resource discovery. State lives in
/// the fakes, so consecutive <see cref="RunAsync"/> calls form one user session. Every command gets <c>--project <see cref="ProjectPath"/></c>;
/// exceptions propagate.
/// </summary>
public sealed class ScenarioHost
{
    public ScenarioHost()
        : this(null)
    {
    }

    /// <summary>
    /// A second developer on the same repository and Azure: shares <see cref="AppConfig"/>, <see cref="Secrets"/>,
    /// <see cref="Discovery"/> and the repository's <see cref="Manifests"/> with <paramref name="teammate"/>, but has their own
    /// user state and local files.
    /// </summary>
    /// <param name="teammate">See above.</param>
    /// <param name="repo">The repository root (default: a temp-like path never touched on disk); pass a real temp directory when a
    /// real file target (<see cref="AppSettingsTarget"/>) works on disk.</param>
    public ScenarioHost(ScenarioHost? teammate, string? repo = null)
    {
        AppConfig = teammate?.AppConfig ?? new();
        Secrets = teammate?.Secrets ?? new();
        Discovery = teammate?.Discovery ?? new();
        Manifests = teammate?.Manifests ?? new();
        Repo = repo ?? Path.Combine(Path.GetTempPath(), "azcfg-scenario", "repo");
        CsprojPath = Path.Combine(Repo, "Orders", "Orders.csproj");
        ProjectPath = Repo;
        Detector = new FixedProjectDetector(new ProjectInfo(Repo, CsprojPath, "Orders", false, "orders-user-secrets"));
    }

    /// <summary>A temp-like absolute path, never touched on disk unless a real directory was passed to the constructor.</summary>
    public string Repo { get; }

    public string CsprojPath { get; }

    public InMemoryAppConfig AppConfig { get; }

    public InMemorySecretStore Secrets { get; }

    /// <summary>Replaces <see cref="Secrets"/> as the commands' <see cref="ISecretStore"/> (e.g. one whose existence check fails).</summary>
    public ISecretStore? SecretStoreOverride { get; set; }

    /// <summary>Replaces the real <see cref="PlanFileService"/> (command tests over a hand-written fake).</summary>
    public IPlanFileService? PlanFileOverride { get; set; }

    /// <summary>
    /// Keystrokes typed at the prompts (<c>\n</c> is Enter): the console is then interactive and a prompt beyond the script throws.
    /// <c>null</c> = a console that is not interactive.
    /// </summary>
    public string? Typed { get; set; }

    /// <summary>Redirects <see cref="Console.Error"/> for each run into <see cref="LastError"/>; global state, so only tests of one class use it.</summary>
    public bool CaptureError { get; set; }

    public string LastError { get; private set; } = string.Empty;

    public InMemoryUserStateStore State { get; } = new();

    public InMemoryLocalTarget Files { get; } = new();

    public FixedResourceDiscovery Discovery { get; }

    /// <summary>App Settings of the apps added with <c>Discovery.AddApp</c> (App Service / Function App remotes, ADR 0014 amendment 2).</summary>
    public InMemoryAppSettingsStore RemoteSettings { get; } = new();

    /// <summary>Further local targets (e.g. the real <c>LocalSettingsTarget</c> on a temp directory), registered next to <see cref="Files"/>.</summary>
    public List<ILocalTarget> ExtraTargets { get; } = [];

    /// <summary>The project's tracked <c>appsettings.json</c> (ADR 0017); registered as a local target only when set.</summary>
    public InMemoryAppSettingsTarget? AppSettings { get; set; }

    /// <summary>
    /// Any <see cref="LocalTargetKind.AppSettings"/> target, e.g. the real Infrastructure <c>AppSettingsTarget</c> on a temp
    /// directory; registered instead of <see cref="AppSettings"/> when set.
    /// </summary>
    public IPatchableLocalTarget? AppSettingsTarget { get; set; }

    /// <summary>The repository's <c>azcfg.json</c> files (in memory, serialized like on disk).</summary>
    public InMemoryProjectManifestStore Manifests { get; }

    /// <summary>Project detection; replace it to model another folder of a monorepo.</summary>
    public FixedProjectDetector Detector { get; set; }

    /// <summary>The <c>--project</c> path every command gets (default <see cref="Repo"/>).</summary>
    public string ProjectPath { get; set; }

    /// <summary>The signed-in Azure account reported by <c>status --check</c>.</summary>
    public FixedAzureAccountProbe Account { get; } = new();

    public ProjectBinding? Binding => State.Binding(Repo);

    public async Task<(int Exit, string Output)> RunAsync(params string[] args)
    {
        var writer = new StringWriter();
        var plain = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors,
            Interactive = Typed is null ? InteractionSupport.No : InteractionSupport.Yes,
            Out = new AnsiConsoleOutput(writer),
            Enrichment = new() { UseDefaultEnrichers = false },
        });
        plain.Profile.Width = 200;
        IAnsiConsole console = Typed is null ? plain : new Commands.ScriptedConsole(plain, new Commands.ScriptedInput(Typed));

        var services = new ServiceCollection()
            .AddSingleton<IConfigStore>(AppConfig)
            .AddSingleton<ISecretStore>(SecretStoreOverride ?? Secrets)
            .AddSingleton<IUserStateStore>(State)
            .AddSingleton<ILocalTarget>(Files)
            .AddSingleton<IProjectDetector>(Detector)
            .AddSingleton<IResourceDiscovery>(Discovery)
            .AddSingleton<IEditorLauncher>(new NoOpEditorLauncher())
            .AddSingleton<ISecretFingerprinter>(sp =>
                new HmacSecretFingerprinter(sp.GetRequiredService<IUserStateStore>().GetOrCreateFingerprintKeyAsync(CancellationToken.None).GetAwaiter().GetResult()))
            .AddSingleton<IEnvironmentResolver, ProfileEnvironmentResolver>()
            .AddSingleton<ISetupService, SetupService>()
            .AddSingleton<IUserSettingsService, UserSettingsService>()
            .AddSingleton<IProjectSettingsService, ProjectSettingsService>()
            .AddSingleton<IProjectService, ProjectService>()
            .AddSingleton<IAzureAccountProbe>(Account)
            .AddSingleton<SecretFingerprints>()
            .AddSingleton<ISyncService, SyncService>()
            .AddSingleton<IAccessErrorClassifier, AzureAccessErrorClassifier>()
            .AddSingleton<ITrackedSettingsReader>(new FixedTrackedSettingsReader())
            .AddSingleton<IProjectManifestStore>(Manifests)
            .AddSingleton<IHealthService, HealthService>()
            .AddSingleton<IAppSettingsStore>(RemoteSettings)
            .AddSingleton<IRemoteConfigProvider, AppServiceSettingsProvider>()
            .AddSingleton<IMigrationService, MigrationService>()
            .AddSingleton<IConfigLayersService, ConfigLayersService>()
            .AddSingleton<IEnvironmentMapService, EnvironmentMapService>()
            .AddSingleton<IConfigComparisonService, ConfigComparisonService>();
        if (PlanFileOverride is { } planFiles)
        {
            services.AddSingleton(planFiles);
        }
        else
        {
            services.AddSingleton<IPlanFileService, PlanFileService>();
        }

        foreach (var target in ExtraTargets)
        {
            services.AddSingleton(target);
        }

        if ((AppSettingsTarget ?? AppSettings) is { } appSettings)
        {
            services.AddSingleton<ILocalTarget>(appSettings);
        }

        var app = new CommandApp(new TypeRegistrar(services));
        app.Configure(c =>
        {
            CliApp.Configure(c);
            c.PropagateExceptions();
            c.ConfigureConsole(console);
        });

        var error = new StringWriter();
        var previous = Console.Error;
        if (CaptureError)
        {
            Console.SetError(error);
        }

        try
        {
            var exit = await app.RunAsync([.. args, "--project", ProjectPath]);
            return (exit, writer.ToString());
        }
        finally
        {
            if (CaptureError)
            {
                Console.SetError(previous);
                LastError = error.ToString();
            }
        }
    }
}
