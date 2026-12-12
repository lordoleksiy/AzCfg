using System.Collections.Concurrent;
using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;

namespace AzCfg.Core.Security;

/// <summary>
/// Fingerprints of Key Vault secrets for view reads (ADR 0019 amendment, decision 16), cached in memory for the process. A
/// versioned secret URI is immutable: its fingerprint is read once. Versionless URIs cost one <see cref="ISecretStore.ListNamesAsync"/>
/// per vault per call; a secret is read again only when its <see cref="SecretNameInfo.UpdatedOn"/> changed (or is unknown). A vault
/// that cannot be listed falls back to reading each secret, uncached. Reads run in parallel, at most <see cref="MaxParallelReads"/>
/// at a time; a failed read is thrown and caches nothing. Only fingerprints are kept: values never enter the cache, logs or state.
/// </summary>
public sealed class SecretFingerprints(ISecretStore store, ISecretFingerprinter fingerprinter) : ISecretFingerprintCache
{
    public const int MaxParallelReads = 4;

    private readonly ConcurrentDictionary<Uri, (string Fingerprint, DateTimeOffset? UpdatedOn)> _cache = new();

    /// <summary>The fingerprint of every distinct URI in <paramref name="secretUris"/>.</summary>
    public async Task<IReadOnlyDictionary<Uri, string>> FingerprintAsync(IEnumerable<Uri> secretUris, CancellationToken ct)
    {
        var result = new ConcurrentDictionary<Uri, string>();
        var reads = new List<(Uri Uri, DateTimeOffset? Stamp, bool Cache)>();
        var uris = secretUris.Distinct().ToList();

        foreach (var uri in uris.Where(IsVersioned))
        {
            if (_cache.TryGetValue(uri, out var hit))
            {
                result[uri] = hit.Fingerprint;
            }
            else
            {
                reads.Add((uri, null, true));
            }
        }

        foreach (var vault in uris.Where(u => !IsVersioned(u)).GroupBy(VaultOf))
        {
            var stamps = await StampsAsync(vault.Key, ct);
            foreach (var uri in vault)
            {
                var stamp = stamps?.GetValueOrDefault(NameOf(uri));
                if (stamp is not null && _cache.TryGetValue(uri, out var hit) && hit.UpdatedOn == stamp)
                {
                    result[uri] = hit.Fingerprint;
                }
                else
                {
                    reads.Add((uri, stamp, stamp is not null));
                }
            }
        }

        await Parallel.ForEachAsync(reads, new ParallelOptions { MaxDegreeOfParallelism = MaxParallelReads, CancellationToken = ct }, async (read, token) =>
        {
            var fingerprint = fingerprinter.Fingerprint(new SecretString(await store.GetAsync(read.Uri, token)));
            result[read.Uri] = fingerprint;
            if (read.Cache)
            {
                _cache[read.Uri] = (fingerprint, read.Stamp);
            }
        });

        return result;
    }

    public void Clear() => _cache.Clear();

    /// <summary>The <c>UpdatedOn</c> of every listed secret by name (case-insensitive, as Key Vault names are); <c>null</c> when the vault cannot be listed.</summary>
    private async Task<Dictionary<string, DateTimeOffset?>?> StampsAsync(Uri vault, CancellationToken ct)
    {
        try
        {
            var names = await store.ListNamesAsync(vault, ct);
            var stamps = new Dictionary<string, DateTimeOffset?>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in names)
            {
                stamps[name.Name] = name.UpdatedOn;
            }

            return stamps;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return null; // e.g. no list permission: every secret of this vault is read, as before the cache
        }
    }

    /// <summary><c>https://{vault}/secrets/{name}/{version}</c>.</summary>
    private static bool IsVersioned(Uri uri) => Segments(uri).Length >= 3;

    private static Uri VaultOf(Uri uri) => new(uri.GetLeftPart(UriPartial.Authority) + "/");

    private static string NameOf(Uri uri) => Segments(uri) is [_, var name, ..] ? name : uri.AbsolutePath;

    private static string[] Segments(Uri uri) => uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
}
