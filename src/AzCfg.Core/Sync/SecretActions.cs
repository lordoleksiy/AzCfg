using AzCfg.Core.Model;

namespace AzCfg.Core.Sync;

/// <summary>What writing a secret does (ADR 0018 amendment 2, B1), shared by <c>SyncService</c> and the plan file.</summary>
internal static class SecretActions
{
    /// <summary>
    /// A missing name is <see cref="SecretAction.NewSecret"/>; an existing (enabled or disabled) or unchecked (<paramref name="presence"/>
    /// <c>null</c>) name, or the very secret the key already references, is <see cref="SecretAction.NewVersion"/>. The warning
    /// (amendment 1, A2) is <see cref="SyncWarningKind.SecretExists"/> unless the secret is new or is the key's own; it names the vault and the
    /// secret, never a value.
    /// </summary>
    public static (SecretAction Action, SyncWarning? Warning) Decide(string key, Uri vault, string name, ConfigEntry? before, SecretPresence? presence)
    {
        if (before?.Value is ConfigValue.KeyVaultRef current && SecretVaults.RefersTo(current.SecretUri, vault, name))
        {
            return (SecretAction.NewVersion, null);
        }

        return presence switch
        {
            SecretPresence.Missing => (SecretAction.NewSecret, null),
            SecretPresence.Disabled => (SecretAction.NewVersion, new SyncWarning(SyncWarningKind.SecretExists, key, $"Key Vault secret '{name}' in {vault.Host} is disabled; applying writes a new version of it.")),
            SecretPresence.Enabled => (SecretAction.NewVersion, new SyncWarning(SyncWarningKind.SecretExists, key, $"Key Vault secret '{name}' already exists in {vault.Host}; applying writes a new version of it.")),
            _ => (SecretAction.NewVersion, new SyncWarning(SyncWarningKind.SecretExists, key, $"Could not check whether Key Vault secret '{name}' exists in {vault.Host}; applying may write a new version of an existing secret.")),
        };
    }

    /// <summary>ADR 0024 D9: a plain value of <paramref name="key"/> is replaced with a Key Vault reference. Not blocking.</summary>
    public static SyncWarning PlainValueReplaced(string key) =>
        new(SyncWarningKind.PlainValueReplaced, key, $"The plain value of '{key}' is replaced with a Key Vault reference; it is no longer in the current configuration.");
}
