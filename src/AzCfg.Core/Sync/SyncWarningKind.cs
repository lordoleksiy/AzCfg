namespace AzCfg.Core.Sync;

/// <summary>Kinds of <see cref="SyncWarning"/> (ADR 0008, ADR 0017).</summary>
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
}
