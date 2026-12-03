using AzCfg.Core.Model;
using AzCfg.Core.Sync;

namespace AzCfg.Core.Remotes;

/// <summary>
/// A remote configuration source (ADR 0014). Implementations are Core adapters over Infrastructure ports; entries use the
/// canonical <c>Key:Path</c> form with <see cref="ConfigScope"/>.
/// </summary>
public interface IRemoteConfigProvider
{
    RemoteKind Kind { get; }

    RemoteCapabilities Capabilities { get; }

    /// <summary>Built-in ignore patterns (e.g. <c>WEBSITE_*</c>); such keys never appear in reads, plans or migration.</summary>
    IReadOnlyList<string> PlatformIgnore { get; }

    IAsyncEnumerable<ConfigEntry> ReadAsync(RemoteLocation location, string service, CancellationToken ct);

    Task<ApplyResult> ApplyAsync(RemoteLocation location, string service, IReadOnlyList<Change> changes, CancellationToken ct);
}
