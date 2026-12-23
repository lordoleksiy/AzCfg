using AzCfg.Core.Mapping;
using AzCfg.Core.Model;

namespace AzCfg.Core.Sync;

/// <summary>Which vault and secret a setting refers to; shared by <c>SyncService</c> and the plan file (ADR 0018, ADR 0024).</summary>
internal static class SecretVaults
{
    /// <summary>The vault (scheme and host) of a secret URI.</summary>
    public static Uri Vault(Uri uri) => new(uri.GetLeftPart(UriPartial.Authority));

    /// <summary>The secret URI of a Key Vault reference; <c>null</c> for a plain value.</summary>
    public static Uri? ReferencedUri(ConfigValue value) => value switch
    {
        ConfigValue.KeyVaultRef r => r.SecretUri,
        ConfigValue.ResolvedSecret r => r.SecretUri,
        _ => null,
    };

    /// <summary>The vault most keys of <paramref name="scope"/> reference (ties: ordinal URI order); <c>null</c> when none does.</summary>
    public static Uri? MostFrequentVault(IEnumerable<ConfigEntry> raw, ConfigScope scope) => raw.Where(e => e.Scope == scope)
        .Select(e => ReferencedUri(e.Value))
        .OfType<Uri>().Select(Vault).GroupBy(v => v).OrderByDescending(g => g.Count()).ThenBy(g => g.Key.AbsoluteUri, StringComparer.Ordinal)
        .Select(g => g.Key).FirstOrDefault();

    /// <summary>The identity of a secret version for reading: vault, name and version (none = the current one), ignoring case.</summary>
    public static string VersionKey(Uri secretUri)
    {
        var segments = secretUri.IsAbsoluteUri ? secretUri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries) : [];
        var at = Array.IndexOf(segments, "secrets");
        return at < 0 ? secretUri.OriginalString.ToLowerInvariant() : $"{secretUri.Host}/{string.Join('/', segments.Skip(at + 1))}".ToLowerInvariant();
    }

    /// <summary>Both URIs name the same secret (same vault and name, any version); a malformed URI is the same as none.</summary>
    public static bool SameSecret(Uri a, Uri b) =>
        a.IsAbsoluteUri && b.IsAbsoluteUri
        && string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase)
        && KeyMapper.TrySecretNameOf(a) is { } x && KeyMapper.TrySecretNameOf(b) is { } y
        && string.Equals(x, y, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether <paramref name="secretUri"/> is the secret <paramref name="name"/> (any version) of <paramref name="vault"/>.</summary>
    public static bool RefersTo(Uri secretUri, Uri vault, string name) =>
        Uri.Compare(Vault(secretUri), vault, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0
        && string.Equals(KeyMapper.SecretNameOf(secretUri), name, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// ADR 0018 amendment 2, B2: <see cref="SyncWarningKind.SecretShared"/> when other keys of the environment (service or <c>global</c>) reference
    /// the secret that a new version is written to; <c>null</c> when none does. Names keys, never values.
    /// </summary>
    public static SyncWarning? SharedSecretWarning(string key, ConfigScope scope, Uri vault, string name, IReadOnlyList<ConfigEntry> raw)
    {
        var others = raw
            .Where(e => !(e.Key == key && e.Scope == scope) && ReferencedUri(e.Value) is { } uri && RefersTo(uri, vault, name))
            .Select(e => e.Scope == ConfigScope.Global ? $"global:{e.Key}" : e.Key)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        return others.Count == 0
            ? null
            : new(SyncWarningKind.SecretShared, key, $"Key Vault secret '{name}' is also used by {string.Join(", ", others)}; a new version changes their value too.");
    }
}
