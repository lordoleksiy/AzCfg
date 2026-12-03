namespace AzCfg.Infrastructure.InMemory;

/// <summary>
/// The in-memory Azure + user state of one test or demo session: App Configuration, Key Vault, user state, the user-secrets
/// file, resource discovery and the credential. Wire it with <see cref="InMemoryServiceCollectionExtensions.AddAzCfgInMemory"/>.
/// </summary>
public sealed class InMemoryWorld
{
    public InMemoryAppConfig AppConfig { get; } = new();

    public InMemorySecretStore Secrets { get; } = new();

    /// <summary>App Settings of the apps added via <c>Discovery.AddApp</c> (<see cref="InMemoryAppSettingsStore.Seed"/> sets initial values).</summary>
    public InMemoryAppSettingsStore AppSettings { get; } = new();

    public InMemoryUserStateStore State { get; } = new();

    public InMemoryProjectManifestStore Manifests { get; } = new();

    public InMemoryLocalTarget UserSecrets { get; } = new();

    public FixedResourceDiscovery Discovery { get; } = new();

    public StaticTokenCredential Credential { get; init; } = new();

    /// <summary><c>null</c> keeps the real <c>CsprojDetector</c> (scans real folders).</summary>
    public FixedProjectDetector? Detector { get; init; }

    /// <summary>The keys of git-tracked <c>appsettings*.json</c> files seen by the health check (none by default; no git).</summary>
    public FixedTrackedSettingsReader TrackedSettings { get; init; } = new();
}
