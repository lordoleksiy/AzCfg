namespace AzCfg.Core.Plans;

/// <summary>What a row of a plan file does (ADR 0024 D1).</summary>
public enum PlanOperation
{
    /// <summary>Writes a plain value, or for a sensitive row a Key Vault secret and its reference.</summary>
    Set,
    Delete,

    /// <summary>Links the key to an existing secret; Key Vault is not changed.</summary>
    Reference,
}
