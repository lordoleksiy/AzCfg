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

    /// <summary>
    /// Key Vault secret URIs referenced by any setting, platform settings included (ADR 0023 D6): a secret behind
    /// <c>AzureWebJobsStorage</c> is in use although sync never shows that key.
    /// </summary>
    IAsyncEnumerable<Uri> ReadSecretReferencesAsync(RemoteLocation location, CancellationToken ct);

    Task<ApplyResult> ApplyAsync(RemoteLocation location, string service, IReadOnlyList<Change> changes, CancellationToken ct);

    /// <summary>
    /// As <see cref="ReadAsync(RemoteLocation, string, CancellationToken)"/>, also leaving out keys matching the user's
    /// <paramref name="keep"/> patterns (<see cref="BoundRemote.Keep"/>, <c>IgnoreRules</c> syntax). Additive: <c>SyncService</c> calls this form.
    /// </summary>
    IAsyncEnumerable<ConfigEntry> ReadAsync(RemoteLocation location, string service, IReadOnlyList<string>? keep, CancellationToken ct) =>
        ReadAsync(location, service, ct);

    /// <summary>
    /// As <see cref="ApplyAsync(RemoteLocation, string, IReadOnlyList{Change}, CancellationToken)"/>; keys matching
    /// <paramref name="keep"/> are preserved untouched on writes. Additive: <c>SyncService</c> calls this form.
    /// </summary>
    Task<ApplyResult> ApplyAsync(RemoteLocation location, string service, IReadOnlyList<Change> changes, IReadOnlyList<string>? keep, CancellationToken ct) =>
        ApplyAsync(location, service, changes, ct);
}
