namespace AzCfg.Core.Sync;

/// <summary>A reason <c>ISyncService.ApplyAsync</c> refuses a plan (see <see cref="ApplyGuard"/>).</summary>
public enum ApplyBlocker
{
    /// <summary>The plan has conflicts.</summary>
    Conflicts,

    /// <summary>A new secret has no Key Vault yet (<see cref="SyncPlan.RequiresVaultChoice"/>).</summary>
    VaultChoiceRequired,

    /// <summary>The environment is protected and its name was not typed (<see cref="ApplyOptions.ConfirmedEnvironment"/>, ignoring case).</summary>
    EnvironmentNotConfirmed,

    /// <summary>The plan changes global keys without <see cref="ApplyOptions.ConfirmGlobal"/>.</summary>
    GlobalNotConfirmed,

    /// <summary>The plan changes global keys on a remote without <c>RemoteCapabilities.ServiceScopes</c> (ADR 0014).</summary>
    GlobalNotSupportedByRemote,

    /// <summary>A change of the plan touches a key that is in both local targets (<see cref="SyncWarningKind.DuplicateLocalKey"/>, ADR 0018 D4).</summary>
    DuplicateLocalKey,

    /// <summary>
    /// A change writes a secret name that already exists in the vault (<see cref="SyncWarningKind.SecretExists"/>) without
    /// <see cref="ApplyOptions.ConfirmExistingSecrets"/> (ADR 0018 amendment 1).
    /// </summary>
    ExistingSecretNotConfirmed,
}
