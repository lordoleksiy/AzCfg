namespace AzCfg.Core.Model;

/// <summary>One file of a <see cref="ProjectFileSet"/> with its role and whether it exists on disk (ADR 0020 D2).</summary>
public sealed record ProjectFileEntry(LocalTargetBinding Target, ProjectFileRole Role, bool Exists);
