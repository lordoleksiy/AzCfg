namespace AzCfg.Core.Sync;

/// <summary>Whether two secrets hold the same value (ADR 0024 D8); never a value, length or fingerprint.</summary>
public enum SecretValueComparison
{
    Same,
    Different,

    /// <summary>At least one of the secrets could not be read.</summary>
    Unreadable,
}
