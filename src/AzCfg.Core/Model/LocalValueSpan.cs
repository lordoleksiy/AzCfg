namespace AzCfg.Core.Model;

/// <summary>
/// The span of one key's value in a <see cref="LocalFileText.Text"/> (ADR 0021 D2): char offset and length in the text, 1-based line.
/// <see cref="Key"/> is the configuration key (<c>A:B</c>); <see cref="IsMasked"/> = the span holds <c>"***"</c>, never the value.
/// </summary>
public sealed record LocalValueSpan(string Key, int Start, int Length, int Line, bool IsMasked);
