namespace AzCfg.Core.Abstractions;

/// <summary>The whole application settings dictionary of an App Service / Function App (raw names, e.g. <c>A__B</c>) and its ARM ETag.</summary>
public sealed record AppSettingsSnapshot(IReadOnlyDictionary<string, string> Settings, string? ETag);
