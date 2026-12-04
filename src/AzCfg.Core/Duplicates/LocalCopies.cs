namespace AzCfg.Core.Duplicates;

/// <summary>Copies of one key in files of one runtime layer (ADR 0020 D3); always two or more.</summary>
public sealed record LocalCopies(string Key, IReadOnlyList<LocalCopy> Copies);
