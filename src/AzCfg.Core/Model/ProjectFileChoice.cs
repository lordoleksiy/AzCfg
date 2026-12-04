namespace AzCfg.Core.Model;

/// <summary>A per-user override of the default file set (ADR 0020 D2): a bare file name next to the project and whether azcfg includes it.</summary>
public sealed record ProjectFileChoice(string FileName, bool Included);
