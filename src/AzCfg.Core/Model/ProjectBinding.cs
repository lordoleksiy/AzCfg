namespace AzCfg.Core.Model;

/// <summary>
/// A project's remembered binding (decision 2): which service it reads, which local target receives
/// plain values and which receives secrets (may be the same target), and which vault to use per
/// environment when a new secret is created. <see cref="ActiveEnvironment"/> is the environment
/// currently reflected in the local targets; commands without an explicit environment use it.
/// <see cref="Ignore"/> holds the developer's local ignore patterns (per user, never in the repo; see
/// <c>Sync.IgnoreRules</c>, ADR 0008); <c>null</c> means none. <see cref="Remotes"/> are per-project App Service /
/// Function App remotes (ADR 0014, amendment 2); <c>null</c> = only the primary remote (App Configuration).
/// <see cref="FileSet"/> is the per-user include/exclude override of the project file set (ADR 0020 D2); <c>null</c> = the default.
/// </summary>
public sealed record ProjectBinding(
    string RepoPath,
    string Service,
    LocalTargetBinding ValuesTarget,
    LocalTargetBinding SecretsTarget,
    IReadOnlyDictionary<string, Uri> VaultByEnvironment,
    string? ActiveEnvironment = null,
    IReadOnlyList<string>? Ignore = null,
    IReadOnlyList<Remotes.RemoteBinding>? Remotes = null,
    IReadOnlyList<ProjectFileChoice>? FileSet = null);
