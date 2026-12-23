namespace AzCfg.Core.Plans;

/// <summary>What applying a row does.</summary>
internal enum PlanWrite
{
    /// <summary>A plain setting.</summary>
    Plain,

    /// <summary>A new version of a Key Vault secret and a reference to it.</summary>
    Secret,

    /// <summary>A reference to an existing secret; Key Vault is not changed.</summary>
    Link,

    Delete,
}
