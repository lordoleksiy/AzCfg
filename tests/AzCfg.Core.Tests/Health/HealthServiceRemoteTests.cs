using System.Text.Json;
using AzCfg.Core.Environments;
using AzCfg.Core.Health;
using AzCfg.Core.Model;
using AzCfg.Core.Remotes;
using AzCfg.Core.Security;
using AzCfg.Core.Tests.Fakes;
using AzCfg.Core.UseCases;

namespace AzCfg.Core.Tests.Health;

public sealed class HealthServiceRemoteTests
{
    private const string ApiId = "/subscriptions/s/resourceGroups/rg/providers/Microsoft.Web/sites/api";
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly LocalTargetBinding Target = new(LocalTargetKind.AppSettingsLocal, "/repo/Orders/Orders.csproj", LocalFileFormat.NestedJson);

    private static ProjectBinding Binding() => new("/repo", "orders", Target, Target, new Dictionary<string, Uri>(), "dev",
        Remotes: [new("api", RemoteKind.AppServiceSettings, new Dictionary<string, RemoteLocation> { ["dev"] = new(RemoteKind.AppServiceSettings, ApiId) })]);

    private static ConfigEntry Plain(string key, string value) => new(key, ConfigScope.Service, new ConfigValue.Plain(value));

    private static HealthService Create(ProjectBinding binding, AzCfg.Core.Abstractions.IAppSettingsStore settings, bool withMigration = true)
    {
        var state = new FakeUserStateStore { Profile = new([new("dev", new Uri("https://dev.azconfig.io"), null, false)]), Binding = binding };
        var config = new FakeConfigStore(new() { ["dev"] = ["orders"] }, new() { ["dev"] = [Plain("Same", "1"), Plain("Diff", "old")] });
        var providers = new[] { new AppServiceSettingsProvider(settings) };
        var targets = new[] { new FakeLocalTarget(LocalTargetKind.AppSettingsLocal) };
        var secrets = new FakeSecretStore([]);
        var sync = new SyncService(config, secrets, state, new HmacSecretFingerprinter(new byte[32]), targets);
        return new HealthService(
            state, new SeparateStoresResolver(), config, sync, secrets, new FakeAzureAccountProbe(), targets,
            new StubDetector(), new FakeAccessErrorClassifier(), new FakeTrackedSettingsReader(), new FakeProjectManifestStore(),
            migration: withMigration ? new MigrationService(config, providers) : null);
    }

    private sealed class StubDetector : AzCfg.Core.Abstractions.IProjectDetector
    {
        public Task<IReadOnlyList<ProjectInfo>> DetectAsync(string repoPath, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ProjectInfo>>([new("/repo", "/repo/Orders/Orders.csproj", "Orders", false, null)]);
    }

    private static FakeAppSettingsStore Settings(params (string Key, string Value)[] values)
    {
        var store = new FakeAppSettingsStore();
        store.Set(ApiId, null, values.ToDictionary(v => v.Key, v => v.Value));
        return store;
    }

    [Fact]
    public async Task CheckAsync_ReportsMigrationCandidateCountAndDriftPerKey()
    {
        var service = Create(Binding(), Settings(("Same", "1"), ("Diff", "new"), ("A", "1"), ("B", "2"), ("WEBSITE_X", "w")));

        var report = await service.CheckAsync("/repo", Ct);

        var candidate = Assert.Single(report.Findings, f => f.Kind == HealthCheckKind.MigrationCandidate);
        Assert.Equal(HealthSeverity.Info, candidate.Severity);
        Assert.Contains("2", candidate.Message, StringComparison.Ordinal);
        Assert.Contains("api", candidate.Message, StringComparison.Ordinal);
        var drift = Assert.Single(report.Findings, f => f.Kind == HealthCheckKind.RemoteDrift);
        Assert.Equal(HealthSeverity.Warning, drift.Severity);
        Assert.Equal("Diff", drift.Key);
        Assert.Equal(("api", "api"), (candidate.Remote, drift.Remote));
        Assert.Equal("azcfg diff dev@api dev", drift.Fix);
        Assert.DoesNotContain("\"new\"", JsonSerializer.Serialize(report.Findings), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckAsync_NothingToMigrate_HasNoMigrationFindings()
    {
        var report = await Create(Binding(), Settings(("Same", "1"), ("WEBSITE_X", "w"))).CheckAsync("/repo", Ct);

        Assert.DoesNotContain(report.Findings, f => f.Kind is HealthCheckKind.MigrationCandidate or HealthCheckKind.RemoteDrift);
    }

    [Fact]
    public async Task CheckAsync_WithoutMigrationService_HasNoMigrationFindings()
    {
        var report = await Create(Binding(), Settings(("A", "1")), withMigration: false).CheckAsync("/repo", Ct);

        Assert.DoesNotContain(report.Findings, f => f.Kind is HealthCheckKind.MigrationCandidate or HealthCheckKind.RemoteDrift);
    }

    [Fact]
    public async Task CheckAsync_FailedRemoteRead_IsClassifiedAccessFailure_WithoutMessage()
    {
        var service = Create(Binding(), new ThrowingSettings());

        var report = await service.CheckAsync("/repo", Ct);

        var finding = Assert.Single(report.Findings, f => f.Kind == HealthCheckKind.EnvironmentAccess);
        Assert.Equal(HealthSeverity.Error, finding.Severity);
        Assert.Equal("dev@api", finding.Environment);
        Assert.DoesNotContain("CANARY", finding.Message, StringComparison.Ordinal);
    }

    private sealed class ThrowingSettings : AzCfg.Core.Abstractions.IAppSettingsStore
    {
        public Task<AzCfg.Core.Abstractions.AppSettingsSnapshot> ReadAsync(string resourceId, string? slot, CancellationToken ct) =>
            throw new UnauthorizedAccessException("denied, value=CANARY");

        public Task<AzCfg.Core.Sync.ApplyResult> ReplaceAsync(string resourceId, string? slot, IReadOnlyDictionary<string, string> settings, string? expectedETag, CancellationToken ct) =>
            throw new UnauthorizedAccessException();
    }
}
