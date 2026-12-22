namespace AzCfg.Core.Map;

/// <summary>How a map cell relates to its row's reference: the first readable environment that has the key (ADR 0023 D3).</summary>
public enum MapRelation
{
    /// <summary>Equal plain values, or references to the same secret name ("same reference", never "same value").</summary>
    Same,
    Different,

    /// <summary>The column was read and has no such key.</summary>
    Missing,

    /// <summary>The column (or the local project) could not be read.</summary>
    Unavailable,

    /// <summary>The value exists but is a local secret, which is never compared or shown.</summary>
    NotCompared,
}
