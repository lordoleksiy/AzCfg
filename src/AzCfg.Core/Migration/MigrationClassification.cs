namespace AzCfg.Core.Migration;

/// <summary>How a setting found in an app's App Settings relates to App Configuration (ADR 0014, amendment 2, rule 2).</summary>
public enum MigrationClassification
{
    /// <summary>Not in App Configuration: propose moving it to the app's service scope.</summary>
    MoveToService,

    /// <summary>Same key and same value (secrets: same Key Vault reference) in at least two apps: may go to <c>global:</c> (applied only explicitly).</summary>
    GlobalCandidate,

    /// <summary>Stays in App Settings: a platform key or a user <c>Keep</c> pattern.</summary>
    Keep,

    /// <summary>App Configuration already has the same value.</summary>
    AlreadyThere,

    /// <summary>App Configuration has the key with a different value (<c>RemoteDrift</c>).</summary>
    Drift,
}
