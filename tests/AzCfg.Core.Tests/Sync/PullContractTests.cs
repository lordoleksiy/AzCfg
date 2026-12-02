using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Core.UseCases;

namespace AzCfg.Core.Tests.Sync;

/// <summary>ADR 0017 D3–D5 contract shapes (behaviour arrives with S2a).</summary>
public class PullContractTests
{
    private static readonly ProjectBinding Binding = new(
        "repo",
        "orders",
        new(LocalTargetKind.AppSettings, "a.csproj", LocalFileFormat.NestedJson),
        new(LocalTargetKind.UserSecrets, "a.csproj", LocalFileFormat.NestedJson),
        new Dictionary<string, Uri>());

    private static readonly ConfigEnvironment Dev = new("dev", new Uri("https://dev.azconfig.io"), null, false);

    [Fact]
    public void PullOptions_Defaults_AreNotForcedAndUnconfirmed()
    {
        var options = new PullOptions();

        Assert.False(options.Force);
        Assert.Null(options.ConfirmedEnvironment);
    }

    [Fact]
    public void PullResult_NotBlocked_HasNoBlockReason()
    {
        var result = new PullResult("dev", 1, 0, false, []);

        Assert.Null(result.BlockReason);
        Assert.Null(result.BlockDetail);
    }

    [Fact]
    public void SyncPlanAndDiff_LocalOnly_DefaultEmpty()
    {
        var plan = new SyncPlan(Binding, Dev, [], [], false, false);

        Assert.Empty(plan.LocalOnly);
        Assert.Empty(new ConfigDiff([]).LocalOnly);
    }

    [Fact]
    public async Task PullAsyncWithOptions_DefaultImplementation_DelegatesForce()
    {
        var sync = new RecordingSync();

        await ((ISyncService)sync).PullAsync(Binding, Dev, new PullOptions(Force: true), null, CancellationToken.None);

        Assert.True(sync.Forced);
    }

    private sealed class RecordingSync : ISyncService
    {
        public bool? Forced { get; private set; }

        public Task<PullResult> PullAsync(ProjectBinding binding, ConfigEnvironment env, IProgress<SyncProgress>? progress, bool force, CancellationToken ct)
        {
            Forced = force;
            return Task.FromResult(new PullResult(env.Name, 0, 0, false, []));
        }

        public Task<string> ExportJsonAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct) => throw new NotSupportedException();

        public Task<string> ExportPromoteJsonAsync(ProjectBinding binding, ConfigEnvironment from, ConfigEnvironment to, CancellationToken ct) => throw new NotSupportedException();

        public Task<SyncPlan> PlanPushAsync(ProjectBinding binding, ConfigEnvironment env, PushSource source, CancellationToken ct) => throw new NotSupportedException();

        public Task<ConfigDiff> DiffAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct) => throw new NotSupportedException();

        public Task<SyncSummary> StatusAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct) => throw new NotSupportedException();

        public Task<ApplyResult> ApplyAsync(SyncPlan plan, ApplyOptions options, CancellationToken ct) => throw new NotSupportedException();

        public Task<RemoteConfig> ReadRemoteConfigAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct) => throw new NotSupportedException();

        public Task<PullResult> PullSelectedAsync(ProjectBinding binding, ConfigEnvironment env, IReadOnlyCollection<string> keys, CancellationToken ct) => throw new NotSupportedException();

        public Task ResolveConflictAsync(ProjectBinding binding, ConfigEnvironment env, string key, ConflictResolution resolution, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<string>> UnmanagedLocalKeysAsync(ProjectBinding binding, CancellationToken ct) => throw new NotSupportedException();
    }
}
