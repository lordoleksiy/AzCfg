namespace AzCfg.Core.Sync;

/// <summary>Kinds of <see cref="SyncWarning"/> (ADR 0008, ADR 0017, ADR 0018).</summary>
public enum SyncWarningKind
{
    /// <summary>Store mode: the same key exists under several labels; one copy was chosen.</summary>
    DuplicateLabels,

    /// <summary>Label mode: the key exists only under another label (or none); the change adds an override instead.</summary>
    LabelOverride,

    /// <summary>A local deletion is not applied remotely (upsert push, or the key lives under another label).</summary>
    DeleteSkipped,

    /// <summary>
    /// A pull/<c>use</c> changed a git-tracked <c>appsettings*.json</c> values target (ADR 0017 D5); <see cref="SyncWarning.Key"/>
    /// is the file name. Commit or revert the file.
    /// </summary>
    TrackedFileChanged,

    /// <summary>
    /// A tracked <c>appsettings*.json</c> has a value for a key that is a Key Vault reference: the file's value is ignored,
    /// never pushed and never treated as the secret (ADR 0017 D2).
    /// </summary>
    SecretKeyInTrackedFile,

    /// <summary>A plain value under a secret-like key is written to a tracked <c>appsettings*.json</c> (ADR 0017 D2).</summary>
    SecretLikeKeyInTrackedFile,

    /// <summary>Applying the plan writes App Settings of an App Service / Function App, which restarts the app (ADR 0014).</summary>
    RestartsApp,

    /// <summary>
    /// A key is in both the values and the secrets target (ADR 0018 D4); the secrets copy is used. Pushing a change of that key
    /// is refused (<see cref="ApplyBlocker.DuplicateLocalKey"/>) until one copy is removed. The message names both files, never values.
    /// </summary>
    DuplicateLocalKey,

    /// <summary>
    /// A key read from the separate secrets target is a plain value in App Configuration; push keeps it plain (ADR 0018 D1).
    /// Move it to Key Vault with <c>azcfg edit</c> (<c>{"@kv": "name", "value": …}</c>).
    /// </summary>
    SecretKeyStoredPlain,

    /// <summary>
    /// A change creates a Key Vault secret whose name already exists in the vault, or its existence could not be checked
    /// (ADR 0018 amendment 1). The message names the vault and the secret, never a value. Applying it needs
    /// <see cref="ApplyOptions.ConfirmExistingSecrets"/>.
    /// </summary>
    SecretExists,

    /// <summary>
    /// A new version is written to a secret that other keys of the environment reference too, so their value changes as well
    /// (ADR 0018 amendment 2, B2). Not blocking; the message names the vault, the secret and those keys.
    /// </summary>
    SecretShared,

    /// <summary>A plain value is replaced with a Key Vault reference, so it is no longer in the current configuration (ADR 0024 D9). Not blocking.</summary>
    PlainValueReplaced,

    /// <summary>The source of a plan file changed since the plan was made, or could not be read (ADR 0024 D5). Not blocking.</summary>
    SourceChanged,
}
