namespace AzCfg.Core.Model;

/// <summary>The files azcfg sees for a project: bound targets plus supported files with a role (ADR 0020 D2). <see cref="IsDefault"/> = no per-user override.</summary>
public sealed record ProjectFileSet(IReadOnlyList<ProjectFileEntry> Files, bool IsDefault);
