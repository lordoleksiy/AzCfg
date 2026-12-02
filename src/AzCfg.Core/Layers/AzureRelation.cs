namespace AzCfg.Core.Layers;

/// <summary>How the Azure reference value (last-pull snapshot of the active environment) relates to the local winner (ADR 0017 D6).</summary>
public enum AzureRelation
{
    /// <summary>Local winner equals the Azure value (secrets compared by fingerprint).</summary>
    Same,

    /// <summary>Both exist and differ.</summary>
    Differs,

    /// <summary>Azure has the key; no local layer does.</summary>
    MissingLocally,

    /// <summary>A local layer has the key; Azure does not.</summary>
    MissingInAzure,

    /// <summary>Nothing pulled yet for the active environment: no Azure reference.</summary>
    Unknown,
}
