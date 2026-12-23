using AzCfg.Core.Model;

namespace AzCfg.Core.Map;

/// <summary>
/// One key in one column (ADR 0023 D1): the effective value and where it comes from. <see cref="Plain"/> is <c>null</c> for secrets
/// and absent values; a secret shows only its name and vault (none for a local one).
/// </summary>
public sealed record MapCell(MapRelation Relation)
{
    public string? Plain { get; init; }

    public bool IsSecret { get; init; }

    public string? SecretName { get; init; }

    /// <summary>The vault of the referenced secret (scheme and host).</summary>
    public Uri? Vault { get; init; }

    /// <summary><see cref="ConfigScope.Global"/> in a service's row = inherited from <c>global</c>; <c>null</c> without a value.</summary>
    public ConfigScope? Scope { get; init; }

    public string? Label { get; init; }

    /// <summary>Another environment of the row references the same secret in the same vault (ADR 0023 amendment 1).</summary>
    public bool SameSecret { get; init; }

    /// <summary>File name of the winning local layer; only in the local column.</summary>
    public string? Source { get; init; }
}
