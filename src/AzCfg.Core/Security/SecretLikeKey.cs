namespace AzCfg.Core.Security;

/// <summary>
/// Name-based guess that a configuration key holds a secret (ADR 0012 health, ADR 0017 D2): its last segment contains
/// <c>password</c>, <c>secret</c>, <c>token</c>, <c>apikey</c> or <c>connectionstring</c>, or an enclosing section is
/// <c>ApiKeys</c>, <c>Secrets</c>, <c>Tokens</c>, <c>Passwords</c> or <c>ConnectionStrings</c> (case-insensitive). Array indexes
/// are ignored. Shared by the health check and the sync plan warnings; looks at the key only, never at a value.
/// </summary>
public static class SecretLikeKey
{
    private static readonly string[] Markers = ["password", "secret", "token", "apikey", "connectionstring"];
    private static readonly string[] Sections = ["ApiKeys", "Secrets", "Tokens", "Passwords", "ConnectionStrings"];

    public static bool IsSecretLike(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        var segments = key.Split(':').Where(s => !s.All(char.IsAsciiDigit)).ToArray();
        return segments.Length > 0
            && (Markers.Any(m => segments[^1].Contains(m, StringComparison.OrdinalIgnoreCase))
                || segments[..^1].Any(s => Sections.Contains(s, StringComparer.OrdinalIgnoreCase)));
    }
}
