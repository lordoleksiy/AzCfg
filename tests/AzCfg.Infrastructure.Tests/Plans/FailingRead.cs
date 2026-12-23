using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;

namespace AzCfg.Infrastructure.Tests.Plans;

/// <summary>A store that cannot read one App Configuration store; everything else is the inner store.</summary>
internal sealed class FailingRead(IConfigStore inner, string failingStore) : IConfigStore
{
    public Action? BeforeApply { get; set; }

    public IAsyncEnumerable<ConfigEntry> ReadAsync(ConfigEnvironment env, string service, CancellationToken ct) =>
        env.StoreEndpoint == new Uri(failingStore) ? throw new UnauthorizedAccessException("denied, value=CANARY") : inner.ReadAsync(env, service, ct);

    public IAsyncEnumerable<string> ListServicePrefixesAsync(ConfigEnvironment env, CancellationToken ct) => inner.ListServicePrefixesAsync(env, ct);

    public Task<ApplyResult> ApplyAsync(ConfigEnvironment env, string service, IReadOnlyList<Change> changes, CancellationToken ct)
    {
        BeforeApply?.Invoke();
        return inner.ApplyAsync(env, service, changes, ct);
    }

    public Task<IReadOnlyList<string>> ListLabelsAsync(Uri storeEndpoint, CancellationToken ct) => inner.ListLabelsAsync(storeEndpoint, ct);
}
