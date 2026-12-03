namespace AzCfg.Core.Remotes;

/// <summary>
/// A per-project remote (ADR 0014, amendment 2): an App Service / Function App per environment. <see cref="Keep"/> holds
/// the user's patterns of settings that stay in App Settings and are never proposed for migration; <c>null</c> = none.
/// </summary>
public sealed record RemoteBinding(
    string Name,
    RemoteKind Kind,
    IReadOnlyDictionary<string, RemoteLocation> LocationByEnvironment,
    IReadOnlyList<string>? Keep = null);
