using AzCfg.Core.Model;
using AzCfg.Core.Sync;

namespace AzCfg.Core.Abstractions;

public interface IConfigStore
{
    /// <summary>Reads <c>global:*</c> and <c>&lt;service&gt;:*</c> entries selected by <see cref="ConfigEnvironment.Label"/> (ADR 0008); each entry carries its own label.</summary>
    IAsyncEnumerable<ConfigEntry> ReadAsync(ConfigEnvironment env, string service, CancellationToken ct);

    /// <summary>
    /// Every setting of the store in one pass (ADR 0023 D7), labels selected as in <see cref="ReadAsync"/>; keys without a service prefix
    /// are skipped. The default implementation is for test doubles only.
    /// </summary>
    IAsyncEnumerable<StoreEntry> ReadAllAsync(ConfigEnvironment env, CancellationToken ct) => throw new NotSupportedException();

    IAsyncEnumerable<string> ListServicePrefixesAsync(ConfigEnvironment env, CancellationToken ct);
    Task<ApplyResult> ApplyAsync(ConfigEnvironment env, string service, IReadOnlyList<Change> changes, CancellationToken ct);

    /// <summary>Distinct non-empty labels used in the store, ordinal order (offered by <c>init</c>).</summary>
    Task<IReadOnlyList<string>> ListLabelsAsync(Uri storeEndpoint, CancellationToken ct);
}
