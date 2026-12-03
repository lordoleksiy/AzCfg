using System.Text.Json;
using AzCfg.Cli;
using AzCfg.Cli.Commands;
using AzCfg.Core.Abstractions;
using AzCfg.Core.Environments;
using AzCfg.Core.Health;
using AzCfg.Core.Migration;
using AzCfg.Core.Model;
using AzCfg.Core.Remotes;
using AzCfg.Core.Sync;
using AzCfg.Core.UseCases;
using Microsoft.Extensions.DependencyInjection;
using Spectre.Console;
using Spectre.Console.Cli;

namespace AzCfg.Cli.Tests;

/// <summary>ADR 0014 amendment 2 on the CLI: <c>--remote</c>, <c>env@remote</c>, migration diff and promote steps, health findings.</summary>
public sealed class RemoteCommandTests
{
    private const string Canary = "CANARY-s3cret-value";
    private const string AppId = "/subscriptions/s/resourceGroups/rg/providers/Microsoft.Web/sites/orders-dev";

    private static readonly LocalTargetBinding Target = new(LocalTargetKind.UserSecrets, "/r/Orders.csproj", LocalFileFormat.NestedJson);

    private static readonly ProjectBinding Binding = new("/r", "orders", Target, Target, new Dictionary<string, Uri>(), "dev")
    {
        Remotes =
        [
            new("app", RemoteKind.AppServiceSettings, new Dictionary<string, RemoteLocation>
            {
                ["dev"] = new(RemoteKind.AppServiceSettings, AppId),
                ["prod"] = new(RemoteKind.AppServiceSettings, AppId.Replace("dev", "prod", StringComparison.Ordinal)),
            }),
        ],
    };

    private static readonly MigrationProposal Proposal = new(
        "dev",
        [
            new("app", "orders", "Db:Host", new ConfigValue.Plain("h"), MigrationClassification.MoveToService),
            new("app", "orders", "Db:Password", new ConfigValue.KeyVaultRef(new("https://kv.vault.azure.net/secrets/db")), MigrationClassification.MoveToService),
            new("app", "orders", "Shared:Url", new ConfigValue.Plain("u"), MigrationClassification.GlobalCandidate, "same value in orders, billing"),
            new("app", "orders", "WEBSITE_RUN_FROM_PACKAGE", new ConfigValue.Plain("1"), MigrationClassification.Keep, "platform key"),
            new("app", "orders", "Same", new ConfigValue.Plain("s"), MigrationClassification.AlreadyThere),
            new("app", "orders", "Changed", new ConfigValue.Plain("app-value"), MigrationClassification.Drift, null, new ConfigValue.Plain("ac-value")),
        ],
        ["Functions trigger connections must stay in App Settings"]);

    private sealed class Stubs
    {
        public List<(ConfigEnvironment Env, PushSource Source)> Planned { get; } = [];
        public List<(ConfigEnvironment From, ConfigEnvironment To)> Exports { get; } = [];
        public List<SyncPlan> Applied { get; } = [];
        public List<(IReadOnlyList<ProjectBinding> Bindings, ConfigEnvironment Env)> Proposed { get; } = [];
        public List<(ConfigEnvironment App, ConfigEnvironment Ac, IReadOnlyCollection<string>? Patterns)> Removals { get; } = [];
        public List<(CompareSide Left, CompareSide Right)> Compared { get; } = [];
        public List<string> EditorSaw { get; } = [];
        public HealthReport Report { get; init; } = new(new(true, null, null), [], []);
        public string Export { get; init; } = """{"Db":{"Host":"h"},"Cache":{"Url":"c"}}""";
    }

    private sealed class StubState : IUserStateStore
    {
        public Task<UserProfile?> LoadProfileAsync(CancellationToken ct) => Task.FromResult<UserProfile?>(new(
            [new("dev", new Uri("https://dev.azconfig.io"), null, false), new("prod", new Uri("https://prod.azconfig.io"), null, true)]));
        public Task SaveProfileAsync(UserProfile profile, CancellationToken ct) => throw new NotSupportedException();
        public Task<ProjectBinding?> LoadBindingAsync(string repoPath, CancellationToken ct) => throw new NotSupportedException();
        public Task SaveBindingAsync(ProjectBinding binding, CancellationToken ct) => throw new NotSupportedException();
        public Task<ConfigState?> LoadSnapshotAsync(string repoPath, string environment, CancellationToken ct) => throw new NotSupportedException();
        public Task SaveSnapshotAsync(string repoPath, string environment, ConfigState state, CancellationToken ct) => throw new NotSupportedException();
        public Task DeleteSnapshotsAsync(string repoPath, CancellationToken ct) => throw new NotSupportedException();
        public Task<byte[]> GetOrCreateFingerprintKeyAsync(CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class StubProjects : IProjectService
    {
        public Task<ProjectResolution> ResolveAsync(string repoPath, CancellationToken ct) => Task.FromResult(new ProjectResolution([], true, [], Binding));
        public Task<ProjectBinding> BindAsync(string repoPath, string service, LocalTargetBinding valuesTarget, LocalTargetBinding secretsTarget, CancellationToken ct) => throw new NotSupportedException();
        public Task<ProjectBinding> AddIgnoreAsync(string repoPath, string pattern, CancellationToken ct) => throw new NotSupportedException();
        public Task<ProjectBinding> RemoveIgnoreAsync(string repoPath, string pattern, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class StubSync(Stubs s) : ISyncService
    {
        private static SyncPlan PlanFor(ProjectBinding binding, ConfigEnvironment env, bool global = false) => new(
            binding, env, [new(ChangeKind.Add, null, new("Db:Host", global ? ConfigScope.Global : ConfigScope.Service, new ConfigValue.Plain("h")))], [], false, global);

        public Task<string> ExportPromoteJsonAsync(ProjectBinding binding, ConfigEnvironment from, ConfigEnvironment to, CancellationToken ct)
        {
            s.Exports.Add((from, to));
            return Task.FromResult(s.Export);
        }

        public Task<SyncPlan> PlanPushAsync(ProjectBinding binding, ConfigEnvironment env, PushSource source, CancellationToken ct)
        {
            s.Planned.Add((env, source));
            return Task.FromResult(PlanFor(binding, env, source is PushSource.EditedJson));
        }

        public Task<ApplyResult> ApplyAsync(SyncPlan plan, ApplyOptions options, CancellationToken ct)
        {
            s.Applied.Add(plan);
            return Task.FromResult(new ApplyResult(plan.Changes.Count, []));
        }

        public Task<string> ExportJsonAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct) => throw new NotSupportedException();
        public Task<PullResult> PullAsync(ProjectBinding binding, ConfigEnvironment env, IProgress<SyncProgress>? progress, bool force, CancellationToken ct) => throw new NotSupportedException();
        public Task<ConfigDiff> DiffAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct) => throw new NotSupportedException();
        public Task<SyncSummary> StatusAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct) => throw new NotSupportedException();
        public Task<RemoteConfig> ReadRemoteConfigAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct) => throw new NotSupportedException();
        public Task<PullResult> PullSelectedAsync(ProjectBinding binding, ConfigEnvironment env, IReadOnlyCollection<string> keys, CancellationToken ct) => throw new NotSupportedException();
        public Task ResolveConflictAsync(ProjectBinding binding, ConfigEnvironment env, string key, ConflictResolution resolution, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<string>> UnmanagedLocalKeysAsync(ProjectBinding binding, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class StubMigration(Stubs s) : IMigrationService
    {
        public Task<MigrationProposal> ProposeAsync(IReadOnlyList<ProjectBinding> bindings, ConfigEnvironment env, CancellationToken ct)
        {
            s.Proposed.Add((bindings, env));
            return Task.FromResult(Proposal);
        }

        public Task<SyncPlan> PlanCopyAsync(ProjectBinding binding, ConfigEnvironment appEnv, ConfigEnvironment appConfigurationEnv, IReadOnlyCollection<string> keyPatterns, bool global, CancellationToken ct) => throw new NotSupportedException();

        public Task<SyncPlan> PlanRemoveMigratedAsync(ProjectBinding binding, ConfigEnvironment appEnv, ConfigEnvironment appConfigurationEnv, IReadOnlyCollection<string>? keyPatterns, CancellationToken ct)
        {
            s.Removals.Add((appEnv, appConfigurationEnv, keyPatterns));
            return Task.FromResult(new SyncPlan(
                binding, appEnv, [new(ChangeKind.Delete, new("Same", ConfigScope.Service, new ConfigValue.Plain("s")), null)], [], false, false)
            {
                Warnings = [new(SyncWarningKind.RestartsApp, "", "Writing to orders-dev restarts the app.")],
            });
        }
    }

    private sealed class StubComparison(Stubs s) : IConfigComparisonService
    {
        public Task<ConfigComparison> CompareAsync(ProjectBinding binding, CompareSide left, CompareSide right, CancellationToken ct)
        {
            s.Compared.Add((left, right));
            return Task.FromResult(new ConfigComparison([], 0));
        }
    }

    private sealed class StubHealth(Stubs s) : IHealthService
    {
        public Task<HealthReport> CheckAsync(string repoPath, CancellationToken ct) => Task.FromResult(s.Report);
        public Task<EnvironmentCheck> CheckEnvironmentAsync(ConfigEnvironment env, string? service, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class StubEditor(Stubs s) : IEditorLauncher
    {
        public async Task EditAsync(string path, CancellationToken ct) => s.EditorSaw.Add(await File.ReadAllTextAsync(path, ct));
    }

    private sealed class StubDiscovery : IResourceDiscovery
    {
        public Task<IReadOnlyList<AzureResource>> FindAppConfigStoresAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<AzureResource>> FindKeyVaultsAsync(CancellationToken ct) => throw new NotSupportedException();
    }

    private static async Task<(int Exit, string Output)> Run(Stubs s, params string[] args)
    {
        var writer = new StringWriter();
        var console = AnsiConsole.Create(new() { Out = new AnsiConsoleOutput(writer), Interactive = InteractionSupport.No, Ansi = AnsiSupport.No, ColorSystem = ColorSystemSupport.NoColors, Enrichment = new() { UseDefaultEnrichers = false } });
        console.Profile.Width = 200;
        var services = new ServiceCollection()
            .AddSingleton<IUserStateStore>(new StubState())
            .AddSingleton<IProjectService>(new StubProjects())
            .AddSingleton<ISyncService>(new StubSync(s))
            .AddSingleton<IMigrationService>(new StubMigration(s))
            .AddSingleton<IConfigComparisonService>(new StubComparison(s))
            .AddSingleton<IHealthService>(new StubHealth(s))
            .AddSingleton<IEditorLauncher>(new StubEditor(s))
            .AddSingleton<IResourceDiscovery>(new StubDiscovery())
            .AddSingleton<IProjectSettingsService, Commands.StubProjectSettings>()
            .AddSingleton<IEnvironmentResolver, SeparateStoresResolver>();
        var app = new CommandApp(new TypeRegistrar(services));
        app.Configure(c =>
        {
            c.PropagateExceptions();
            c.ConfigureConsole(console);
            c.AddCommand<DiffCommand>("diff");
            c.AddCommand<PromoteCommand>("promote");
            c.AddCommand<PlanCommand>("plan");
            c.AddCommand<PushCommand>("push");
            c.AddCommand<UseCommand>("use");
            c.AddCommand<StatusCommand>("status");
        });
        var exit = await app.RunAsync(args);
        return (exit, writer.ToString());
    }

    [Fact]
    public async Task Diff_remote_against_its_own_environment_shows_the_migration_groups_and_hints()
    {
        var s = new Stubs();

        var (exit, output) = await Run(s, "diff", "dev@app", "dev");

        Assert.Equal(0, exit);
        var (bindings, env) = Assert.Single(s.Proposed);
        Assert.Equal("dev", env.Name);
        Assert.Null(env.Remote);
        Assert.Equal("app", Assert.Single(Assert.Single(bindings).Remotes!).Name);
        Assert.Empty(s.Compared);
        var order = new[] { "Move to service", "Global candidates", "Keep", "Already there", "Drift" }.Select(g => output.IndexOf(g, StringComparison.Ordinal)).ToArray();
        Assert.All(order, i => Assert.True(i >= 0));
        Assert.Equal(order.Order(), order);
        Assert.Contains("kv-ref https://kv.vault.azure.net/secrets/db", output);
        Assert.Contains("platform key", output);
        Assert.Contains("ac-value", output);
        Assert.Contains("Functions trigger connections", output);
    }

    [Fact]
    public async Task Diff_migration_accepts_either_order_and_json_is_the_proposal()
    {
        var s = new Stubs();

        var (exit, output) = await Run(s, "diff", "dev", "dev@app", "--json");

        Assert.Equal(0, exit);
        Assert.Equal(CliJson.Serialize(Proposal), output.Trim());
        Assert.DoesNotContain(Canary, output, StringComparison.Ordinal);
        Assert.Equal("dev", JsonDocument.Parse(output).RootElement.GetProperty("environment").GetString());
    }

    [Fact]
    public async Task Diff_with_an_unbound_remote_is_a_command_error_naming_the_fix()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Run(new Stubs(), "diff", "dev@worker", "dev"));

        Assert.Contains("azcfg config set project.remote.worker.dev", ex.Message);
    }

    [Fact]
    public async Task Diff_local_against_a_remote_side_compares_the_resolved_environment()
    {
        var s = new Stubs();

        var (exit, _) = await Run(s, "diff", "dev@app");

        Assert.Equal(0, exit);
        var (_, right) = Assert.Single(s.Compared);
        var env = Assert.IsType<CompareSide.Environment>(right).Env;
        Assert.Equal("dev@app", env.DisplayName);
    }

    [Fact]
    public async Task Diff_remote_option_applies_to_the_single_environment()
    {
        var s = new Stubs();

        await Run(s, "diff", "dev", "--remote", "app");

        Assert.Equal("app", Assert.IsType<CompareSide.Environment>(Assert.Single(s.Compared).Right).Env.Remote!.Name);
    }

    [Fact]
    public async Task Plan_remote_resolves_the_environment_with_the_remote()
    {
        var s = new Stubs();

        var (exit, _) = await Run(s, "plan", "--remote", "app");

        Assert.Equal(0, exit);
        var (env, _) = Assert.Single(s.Planned);
        Assert.Equal("dev@app", env.DisplayName);
        Assert.Equal(AppId, env.Remote!.Location.Address);
    }

    [Fact]
    public async Task Push_env_at_remote_is_equal_to_remote_option_and_unknown_remote_fails()
    {
        var s = new Stubs();

        var (exit, _) = await Run(s, "push", "--env", "dev@app", "--yes");

        Assert.Equal(0, exit);
        Assert.Equal("dev@app", Assert.Single(s.Planned).Env.DisplayName);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Run(new Stubs(), "push", "--remote", "nope", "--yes"));
    }

    [Fact]
    public async Task Conflicting_remote_names_are_refused()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Run(new Stubs(), "plan", "--env", "dev@app", "--remote", "other"));

        Assert.Contains("different remotes", ex.Message);
    }

    [Theory]
    [InlineData("use", "dev@app")]
    [InlineData("use", "dev", "--remote", "app")]
    public async Task Use_refuses_a_remote_and_points_to_pull(params string[] args)
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Run(new Stubs(), args));

        Assert.Contains("azcfg pull --env dev --remote app", ex.Message);
    }

    [Fact]
    public async Task Promote_from_a_remote_exports_with_the_remote_and_plans_a_promote_into_the_environment()
    {
        var s = new Stubs();

        var (exit, _) = await Run(s, "promote", "dev@app", "dev", "--yes");

        Assert.Equal(0, exit);
        var (from, to) = Assert.Single(s.Exports);
        Assert.Equal(("dev@app", "dev"), (from.DisplayName, to.DisplayName));
        var (env, source) = Assert.Single(s.Planned);
        Assert.Equal("dev", env.DisplayName);
        Assert.Equal("dev@app", Assert.IsType<PushSource.Promote>(source).FromEnvironment);
        Assert.Single(s.Applied);
    }

    [Fact]
    public async Task Promote_key_filters_the_exported_json_the_editor_sees()
    {
        var s = new Stubs();

        await Run(s, "promote", "dev@app", "dev", "--key", "Db:*", "--yes");

        var saw = JsonDocument.Parse(Assert.Single(s.EditorSaw)).RootElement;
        Assert.Equal("h", saw.GetProperty("Db").GetProperty("Host").GetString());
        Assert.False(saw.TryGetProperty("Cache", out _));
    }

    [Fact]
    public async Task Promote_global_marks_the_keys_global()
    {
        var s = new Stubs();

        var (exit, _) = await Run(s, "promote", "dev@app", "dev", "--global", "--yes");

        Assert.Equal(0, exit);
        var edited = Assert.IsType<PushSource.EditedJson>(Assert.Single(s.Planned).Source);
        Assert.Equal("h", JsonDocument.Parse(edited.Json).RootElement.GetProperty("@global").GetProperty("Db").GetProperty("Host").GetString());
        Assert.Equal("{}", edited.BaseJson);
        Assert.Single(s.Applied);
    }

    [Fact]
    public async Task Promote_delete_plans_the_removal_of_migrated_keys_and_applies_it()
    {
        var s = new Stubs();

        var (exit, output) = await Run(s, "promote", "dev@app", "dev", "--delete", "--key", "Same*", "--yes");

        Assert.Equal(0, exit);
        var (app, ac, patterns) = Assert.Single(s.Removals);
        Assert.Equal(("dev@app", "dev"), (app.DisplayName, ac.DisplayName));
        Assert.Equal(["Same*"], patterns);
        Assert.Empty(s.Exports);
        Assert.Empty(s.Planned);
        Assert.Equal("dev@app", Assert.Single(s.Applied).Environment.DisplayName);
        Assert.Contains("restarts the app", output);
    }

    [Fact]
    public async Task Promote_delete_for_a_protected_environment_needs_its_name()
    {
        var s = new Stubs();

        await Assert.ThrowsAsync<InvalidOperationException>(() => Run(s, "promote", "prod@app", "prod", "--delete", "--yes", "--json"));
        Assert.Empty(s.Applied);

        var (exit, _) = await Run(s, "promote", "prod@app", "prod", "--delete", "--yes", "--confirm", "prod");

        Assert.Equal(0, exit);
        Assert.Single(s.Applied);
    }

    [Theory]
    [InlineData("promote", "dev", "dev", "--delete")]
    [InlineData("promote", "dev@app", "dev@app", "--delete")]
    public async Task Promote_delete_needs_a_remote_source_and_an_app_configuration_target(params string[] args)
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Run(new Stubs(), args));

        Assert.Contains("promote <ENV>@<REMOTE> <ENV> --delete", ex.Message);
    }

    [Fact]
    public async Task Status_check_renders_migration_and_drift_findings_and_json()
    {
        var s = new Stubs
        {
            Report = new(new(true, null, null), [], [
                new(HealthCheckKind.MigrationCandidate, HealthSeverity.Info, "App 'app' has 3 setting(s) that could move to App Configuration.", "dev", Fix: "azcfg diff dev@app dev"),
                new(HealthCheckKind.RemoteDrift, HealthSeverity.Warning, "Key 'Db:Host' differs between App Configuration and 'app'.", "dev", "Db:Host"),
            ]),
        };

        var (exit, output) = await Run(s, "status", "--check");
        var (_, json) = await Run(s, "status", "--check", "--json");

        Assert.Equal(0, exit);
        Assert.Contains("could move to App Configuration", output);
        Assert.Contains("fix: azcfg diff dev@app dev", output);
        Assert.Contains("differs between App Configuration", output);
        var kinds = JsonDocument.Parse(json).RootElement.GetProperty("findings").EnumerateArray().Select(f => f.GetProperty("kind").GetString()).ToList();
        Assert.Equal(["migrationCandidate", "remoteDrift"], kinds);
    }
}
