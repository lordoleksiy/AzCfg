using AzCfg.Core.Model;

namespace AzCfg.Core.Abstractions;

public interface ISecretStore
{
    Task<string> GetAsync(Uri secretUri, CancellationToken ct);
    Task<Uri> SetAsync(Uri vaultUri, string name, string value, CancellationToken ct);

    /// <summary>Whether the secret exists; reads only its properties, never the value. A missing secret is <c>false</c>; other failures (e.g. no permission) throw.</summary>
    Task<bool> ExistsAsync(Uri secretUri, CancellationToken ct);

    /// <summary>
    /// As <see cref="ExistsAsync"/>, but tells a disabled secret from a missing one (ADR 0018 amendment 2, B4). The default
    /// implementation (for test doubles) knows no disabled secrets.
    /// </summary>
    async Task<SecretPresence> GetPresenceAsync(Uri secretUri, CancellationToken ct) =>
        await ExistsAsync(secretUri, ct) ? SecretPresence.Enabled : SecretPresence.Missing;

    /// <summary>Names and enabled flags of every secret in the vault (all pages), sorted by name; never values or versions. A missing or forbidden vault throws, as <see cref="ExistsAsync"/> does.</summary>
    Task<IReadOnlyList<SecretNameInfo>> ListNamesAsync(Uri vaultUri, CancellationToken ct);
}
