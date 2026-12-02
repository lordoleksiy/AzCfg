using AzCfg.Core.Abstractions;
using AzCfg.Core.Environments;
using AzCfg.Core.Health;
using AzCfg.Core.Model;
using AzCfg.Core.Security;
using AzCfg.Core.Tests.Fakes;
using AzCfg.Core.UseCases;

namespace AzCfg.Core.Tests.Health;

/// <summary>ADR 0017 D7: <c>TargetNotConventional</c> (Info) and <c>LocalTargetNotLoaded</c> (Warning); file names only.</summary>
public sealed class HealthServiceConventionsTests
{
    private const string Csproj = "/repo/Orders/Orders.csproj";
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly LocalTargetBinding AppSettingsLocal = new(LocalTargetKind.AppSettingsLocal, Csproj, LocalFileFormat.NestedJson);
    private static readonly LocalTargetBinding UserSecrets = new(LocalTargetKind.UserSecrets, Csproj, LocalFileFormat.NestedJson);
    private static readonly LocalTargetBinding LocalSettings = new(LocalTargetKind.LocalSettings, Csproj, LocalFileFormat.FlatDictionary);
    private static readonly LocalTargetBinding AppSettings = new(LocalTargetKind.AppSettings, Csproj, LocalFileFormat.NestedJson);

    private sealed class Probe(params string[] referenced) : IProjectSourceProbe
    {
        public List<(string Project, string File)> Calls { get; } = [];

        public bool Throws { get; set; }

        public Task<bool> ReferencesFileAsync(ProjectInfo project, string fileName, CancellationToken ct)
        {
            Calls.Add((project.Name, fileName));
            return Throws ? throw new IOException("boom, value=CANARY") : Task.FromResult(referenced.Contains(fileName, StringComparer.OrdinalIgnoreCase));
        }
    }

    private sealed class Detector(ProjectInfo project) : IProjectDetector
    {
        public Task<IReadOnlyList<ProjectInfo>> DetectAsync(string repoPath, CancellationToken ct) => Task.FromResult<IReadOnlyList<ProjectInfo>>([project]);
    }

    private static ProjectInfo Project(ProjectKind kind, string? userSecretsId = "orders-id") =>
        new ProjectInfo("/repo", Csproj, "Orders", kind == ProjectKind.Functions, userSecretsId, kind == ProjectKind.Library) { Kind = kind };

    private static async Task<IReadOnlyList<HealthFinding>> CheckAsync(
        LocalTargetBinding values,
        LocalTargetBinding secrets,
        ProjectInfo project,
        Probe? probe = null,
        bool signedIn = true)
    {
        var binding = new ProjectBinding("/repo", "orders", values, secrets, new Dictionary<string, Uri>());
        var state = new FakeUserStateStore { Profile = new([new("dev", new Uri("https://dev.azconfig.io"), null, false)]), Binding = binding };
        var config = new FakeConfigStore(new() { ["dev"] = ["orders"] }, new() { ["dev"] = [] });
        var vault = new FakeSecretStore([]);
        FakeLocalTarget[] targets = [.. Enum.GetValues<LocalTargetKind>().Select(k => new FakeLocalTarget(k))];
        var service = new HealthService(
            state,
            new SeparateStoresResolver(),
            config,
            new SyncService(config, vault, state, new HmacSecretFingerprinter(new byte[32]), targets),
            vault,
            new FakeAzureAccountProbe(signedIn ? null : new(false, null, "No credential")),
            targets,
            new Detector(project),
            new FakeAccessErrorClassifier(),
            new FakeTrackedSettingsReader(),
            new FakeProjectManifestStore(),
            probe ?? new Probe("appsettings.local.json"));
        return (await service.CheckAsync("/repo", Ct)).Findings;
    }

    [Fact]
    public async Task Conventional_web_binding_has_no_findings()
    {
        Assert.Empty(await CheckAsync(AppSettingsLocal, UserSecrets, Project(ProjectKind.Web)));
    }

    [Fact]
    public async Task Conventional_functions_binding_has_no_findings()
    {
        Assert.Empty(await CheckAsync(LocalSettings, LocalSettings, Project(ProjectKind.Functions, userSecretsId: null)));
    }

    [Fact]
    public async Task Web_binding_with_values_in_appsettings_json_is_info_not_conventional()
    {
        var findings = await CheckAsync(AppSettings, UserSecrets, Project(ProjectKind.Web));

        var finding = Assert.Single(findings);
        Assert.Equal((HealthCheckKind.TargetNotConventional, HealthSeverity.Info), (finding.Kind, finding.Severity));
        Assert.Contains("appsettings.local.json", finding.Message);
        Assert.Contains("user-secrets", finding.Message);
        Assert.Equal("azcfg config set project.values appsettings-local:/repo/Orders/Orders.csproj", finding.Fix);
    }

    [Fact]
    public async Task Functions_project_bound_to_user_secrets_is_info_with_the_functions_reason()
    {
        var findings = await CheckAsync(LocalSettings, UserSecrets, Project(ProjectKind.Functions));

        var finding = Assert.Single(findings, f => f.Kind == HealthCheckKind.TargetNotConventional);
        Assert.Equal(HealthSeverity.Info, finding.Severity);
        Assert.Contains("local.settings.json", finding.Message);
        Assert.Equal("azcfg config set project.secrets local-settings:/repo/Orders/Orders.csproj", finding.Fix);
    }

    [Fact]
    public async Task Library_project_has_no_convention_finding()
    {
        Assert.DoesNotContain(
            await CheckAsync(AppSettingsLocal, UserSecrets, Project(ProjectKind.Library)),
            f => f.Kind == HealthCheckKind.TargetNotConventional);
    }

    [Fact]
    public async Task Appsettings_local_json_not_referenced_in_source_is_a_warning()
    {
        var probe = new Probe();

        var findings = await CheckAsync(AppSettingsLocal, UserSecrets, Project(ProjectKind.Web), probe);

        var finding = Assert.Single(findings);
        Assert.Equal((HealthCheckKind.LocalTargetNotLoaded, HealthSeverity.Warning), (finding.Kind, finding.Severity));
        Assert.Contains("'appsettings.local.json'", finding.Message);
        Assert.DoesNotContain("/repo", finding.Message);
        Assert.Equal([("Orders", "appsettings.local.json")], probe.Calls);
    }

    [Fact]
    public async Task Custom_values_file_name_is_probed_by_its_file_name()
    {
        var custom = new LocalTargetBinding(LocalTargetKind.AppSettingsLocal, Csproj, LocalFileFormat.NestedJson, "dev.settings.json");
        var probe = new Probe("appsettings.local.json");

        var findings = await CheckAsync(custom, UserSecrets, Project(ProjectKind.Web), probe);

        Assert.Contains(findings, f => f.Kind == HealthCheckKind.LocalTargetNotLoaded && f.Message.Contains("'dev.settings.json'", StringComparison.Ordinal));
        Assert.Equal([("Orders", "dev.settings.json")], probe.Calls);
    }

    [Fact]
    public async Task User_secrets_without_UserSecretsId_is_a_warning_with_the_init_fix()
    {
        var findings = await CheckAsync(AppSettingsLocal, UserSecrets, Project(ProjectKind.Web, userSecretsId: null));

        var finding = Assert.Single(findings);
        Assert.Equal((HealthCheckKind.LocalTargetNotLoaded, HealthSeverity.Warning), (finding.Kind, finding.Severity));
        Assert.Contains("UserSecretsId", finding.Message);
        Assert.Equal("dotnet user-secrets init --project /repo/Orders/Orders.csproj", finding.Fix);
    }

    [Fact]
    public async Task Local_settings_json_in_a_non_functions_project_is_a_warning_once_for_a_shared_target()
    {
        var findings = await CheckAsync(LocalSettings, LocalSettings, Project(ProjectKind.Web));

        var notLoaded = Assert.Single(findings, f => f.Kind == HealthCheckKind.LocalTargetNotLoaded);
        Assert.Contains("'local.settings.json'", notLoaded.Message);
        Assert.Contains(findings, f => f.Kind == HealthCheckKind.TargetNotConventional);
    }

    [Fact]
    public async Task Local_checks_run_when_not_signed_in()
    {
        var findings = await CheckAsync(AppSettingsLocal, UserSecrets, Project(ProjectKind.Web, userSecretsId: null), new Probe(), signedIn: false);

        Assert.Equal(2, findings.Count(f => f.Kind == HealthCheckKind.LocalTargetNotLoaded));
    }

    [Fact]
    public async Task A_failing_source_probe_is_not_a_finding_and_does_not_leak()
    {
        var findings = await CheckAsync(AppSettingsLocal, UserSecrets, Project(ProjectKind.Web), new Probe { Throws = true });

        Assert.Empty(findings);
    }

    [Fact]
    public async Task Without_a_source_probe_only_the_reference_check_is_skipped()
    {
        var binding = new ProjectBinding("/repo", "orders", AppSettingsLocal, UserSecrets, new Dictionary<string, Uri>());
        var state = new FakeUserStateStore { Profile = new([]), Binding = binding };
        var config = new FakeConfigStore(new(), new());
        var vault = new FakeSecretStore([]);
        FakeLocalTarget[] targets = [new(LocalTargetKind.AppSettingsLocal), new(LocalTargetKind.UserSecrets)];
        var service = new HealthService(
            state,
            new SeparateStoresResolver(),
            config,
            new SyncService(config, vault, state, new HmacSecretFingerprinter(new byte[32]), targets),
            vault,
            new FakeAzureAccountProbe(),
            targets,
            new Detector(Project(ProjectKind.Web, userSecretsId: null)),
            new FakeAccessErrorClassifier(),
            new FakeTrackedSettingsReader(),
            new FakeProjectManifestStore());

        var finding = Assert.Single((await service.CheckAsync("/repo", Ct)).Findings);

        Assert.Contains("UserSecretsId", finding.Message);
    }
}
