namespace AzCfg.Core.Plans;

/// <summary>Why a row is <see cref="PlanStatus.Blocked"/> (ADR 0024 D3).</summary>
public enum PlanReason
{
    /// <summary>The file holds a value for a key that is a Key Vault reference in the target.</summary>
    SecretValueInFile,

    /// <summary>The secret has another state than in the plan: applied already, or written by someone else.</summary>
    SecretUpdated,

    /// <summary>The target changed since the plan was made.</summary>
    Stale,

    /// <summary>The key to delete exists only under another label.</summary>
    OtherLabel,
    VaultUnknown,

    /// <summary>The file names a vault that azcfg would not choose itself.</summary>
    VaultMismatch,
    SecretNotFound,
    SecretDisabled,

    /// <summary>The vault of the secret to link cannot be listed.</summary>
    SecretNotChecked,

    /// <summary>Another row of the plan writes the same secret.</summary>
    DuplicateSecret,
}
