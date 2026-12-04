using AzCfg.Core.Environments;
using AzCfg.Core.Model;
using AzCfg.Ui.Application.Configuration;

namespace AzCfg.Ui.Tests.Features.Browse.Fakes;

/// <summary>Answers with <see cref="Rows"/> (remote-only for a non-active environment), records loads, can be held back with <see cref="Gate"/> or fail.</summary>
internal sealed class FakeConfigurationService : IConfigurationService
{
    public List<string> Loads { get; } = [];

    /// <summary>Per load: whether a remote snapshot to reuse was passed (a reload after a local write).</summary>
    public List<bool> Reused { get; } = [];

    public IReadOnlyList<ConfigRow> Rows { get; set; } = [];

    public IReadOnlyList<Core.Sync.SyncWarning> Warnings { get; set; } = [];

    public string RemoteJson { get; set; } = "{}";

    public string LocalJson { get; set; } = "{}";

    /// <summary>The sync summary that comes with a loaded view of the active environment (ADR 0019); none = no snapshot.</summary>
    public Core.Sync.SyncSummary? Summary { get; set; }

    public TaskCompletionSource? Gate { get; set; }

    public Exception? Failure { get; set; }

    public Task<ConfigurationView> LoadAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct) => LoadAsync(binding, env, null, ct);

    public async Task<ConfigurationView> LoadAsync(ProjectBinding binding, ConfigEnvironment env, RemoteSnapshot? reuse, CancellationToken ct)
    {
        Reused.Add(reuse is not null);
        Loads.Add(env.DisplayName);
        if (Gate is { } gate)
        {
            await gate.Task;
        }

        if (Failure is { } failure)
        {
            throw failure;
        }

        var remoteOnly = env.Remote is not null || !EnvironmentRules.IsActive(binding, env);
        return new ConfigurationView(binding, env, remoteOnly, Rows, Warnings, DateTimeOffset.UnixEpoch.AddSeconds(Loads.Count))
        {
            Snapshot = remoteOnly || Summary is null ? null : new RemoteSnapshot(new Core.Sync.RemoteConfig(env, [], []), null, Summary),
        };
    }

    public string ToJson(ConfigurationView view, ConfigSide side) => side == ConfigSide.Remote ? RemoteJson : LocalJson;
}
