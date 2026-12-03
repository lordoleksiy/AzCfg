namespace AzCfg.Core.Health;

/// <summary>The check a <see cref="HealthFinding"/> comes from (ADR 0013 amendment, CLI 0.5.0).</summary>
public enum HealthCheckKind
{
    AzureSignIn,
    EnvironmentAccess,
    SecretsTargetNotIgnored,
    ValuesTargetNotIgnored,
    DeadSecretReference,
    SecretNotVerified,
    KeyMissingInEnvironments,
    BindingMismatch,

    /// <summary>A git-tracked <c>appsettings*.json</c> has a value under a secret-like key (ADR 0012, health).</summary>
    SecretLikeKeyInTrackedFile,

    /// <summary>The project manifest <c>azcfg.json</c> is unreadable, fails the schema or has an unsupported version (ADR 0012, health).</summary>
    ManifestInvalid,

    /// <summary>The binding differs from the project kind's recommended targets (Info; ADR 0017 D7).</summary>
    TargetNotConventional,

    /// <summary>
    /// A bound target the app does not load at runtime (Warning; ADR 0017 D7, backlog MV5): <c>appsettings.local.json</c> or a
    /// custom file not referenced in the project's <c>*.cs</c>, user-secrets without <c>UserSecretsId</c>,
    /// <c>local.settings.json</c> in a non-Functions project.
    /// </summary>
    LocalTargetNotLoaded,

    /// <summary>An app's App Settings hold settings that could move to App Configuration (Info, count per app; ADR 0014 amendment 2).</summary>
    MigrationCandidate,

    /// <summary>A key is in App Configuration and in an app's App Settings of the same environment with different values (Warning).</summary>
    RemoteDrift,
}
