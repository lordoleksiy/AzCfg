using AzCfg.Core.Model;
using AzCfg.Core.Remotes;
using AzCfg.Ui.Application.Remotes;

namespace AzCfg.Ui.Tests.Features.Sync.Fakes;

/// <summary>Resolves any remote of the binding; "Mark Keep" is recorded and returns the binding with the pattern added.</summary>
internal sealed class FakeRemoteService : IRemoteService
{
    public List<(string Remote, string Pattern)> Kept { get; } = [];

    public IReadOnlyList<RemoteOption> Options(ProjectBinding binding, string environment) =>
        [new(null, "App Configuration", null, true), .. (binding.Remotes ?? []).Select(r => new RemoteOption(r.Name, $"App settings of {r.Name}-app", $"{r.Name}-app", true))];

    public ConfigEnvironment Resolve(ProjectBinding binding, ConfigEnvironment env, string? remote) =>
        remote is null ? env : env with { Remote = new BoundRemote(remote, new RemoteLocation(RemoteKind.AppServiceSettings, $"{remote}-app")) };

    public Task<IReadOnlyList<AzureResource>> ListAppsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<AzureResource>>([]);

    public Task<ProjectBinding> SetLocationAsync(ProjectBinding binding, string remote, string environment, string? location, CancellationToken ct) => Task.FromResult(binding);

    public Task<ProjectBinding> AddKeepAsync(ProjectBinding binding, string remote, string pattern, CancellationToken ct)
    {
        Kept.Add((remote, pattern));
        return Task.FromResult(binding with
        {
            Remotes = [.. (binding.Remotes ?? []).Select(r => r.Name == remote ? r with { Keep = [.. r.Keep ?? [], pattern] } : r)],
        });
    }
}
