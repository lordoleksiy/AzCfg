namespace AzCfg.Core.Sync;

/// <summary>What a change does with its Key Vault secret (ADR 0018 amendment 2).</summary>
public enum SecretAction
{
    /// <summary>The name does not exist in the vault: a new secret is created.</summary>
    NewSecret,

    /// <summary>
    /// The name exists in the vault (enabled or disabled), or could not be checked: a new version is written. Other keys that
    /// reference the secret change too.
    /// </summary>
    NewVersion,

    /// <summary>Only a reference to an existing secret is written; Key Vault is not changed.</summary>
    LinkExisting,
}
