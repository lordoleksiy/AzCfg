namespace AzCfg.Core.Model;

/// <summary>
/// The real text of a local file for the File lens (ADR 0021 D2), with every value that <c>LocalSecrecy.IsMaskedInText</c> marks
/// replaced by <c>"***"</c>. A missing file: <see cref="Text"/> is empty and <see cref="LocalFileStamp.Hash"/> is <c>null</c>.
/// <see cref="Unreadable"/> is the value-free reason a file could not be parsed; <see cref="Text"/> is then the raw text, or
/// <c>null</c> when the file could hold a masked value. <see cref="Stamp"/> is the stamp of the bytes read (ADR 0019 D3).
/// </summary>
public sealed record LocalFileText(string? Text, IReadOnlyList<LocalValueSpan> Spans, LocalFileStamp Stamp, string? Unreadable = null);
