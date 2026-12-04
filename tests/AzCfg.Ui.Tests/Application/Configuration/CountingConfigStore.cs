using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;

namespace AzCfg.Ui.Tests.Application.Configuration;

/// <summary>Counts <see cref="ReadAsync"/> calls (one per App Configuration read) of the wrapped store.</summary>
internal sealed class CountingConfigStore(IConfigStore inner) : IConfigStore
{
    public int Reads { get; private set; }

    public IAsyncEnumerable<ConfigEntry> ReadAsync(ConfigEnvironment env, string service, CancellationToken ct)
    {
        Reads++;
        return inner.ReadAsync(env, service, ct);
    }

    public IAsyncEnumerable<string> ListServicePrefixesAsync(ConfigEnvironment env, CancellationToken ct) => inner.ListServicePrefixesAsync(env, ct);

    public Task<ApplyResult> ApplyAsync(ConfigEnvironment env, string service, IReadOnlyList<Change> changes, CancellationToken ct) => inner.ApplyAsync(env, service, changes, ct);

    public Task<IReadOnlyList<string>> ListLabelsAsync(Uri storeEndpoint, CancellationToken ct) => inner.ListLabelsAsync(storeEndpoint, ct);

    public void Reset() => Reads = 0;
}
