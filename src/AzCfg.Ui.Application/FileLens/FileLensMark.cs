namespace AzCfg.Ui.Application.FileLens;

/// <summary>
/// One key's line in the File lens (ADR 0021 D1): <see cref="Key"/> as the file writes it, <see cref="RowKey"/> the Browse row it joins
/// (<c>null</c> when the key model has no row for it), its badges and whether the value is masked.
/// </summary>
public sealed record FileLensMark(string Key, string? RowKey, int Line, int Start, int Length, bool IsMasked, IReadOnlyList<FileLensBadge> Badges);
