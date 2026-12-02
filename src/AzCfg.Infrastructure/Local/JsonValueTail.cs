namespace AzCfg.Infrastructure.Local;

/// <summary>
/// What follows a value on its line (see <see cref="JsonTextLayout.TailOf"/>). <see cref="End"/> is after the last comma or
/// comment that belongs to the value (trailing spaces excluded); <see cref="MarkerStart"/>..<see cref="MarkerEnd"/> is the
/// whitespace and <c>@global</c> comment (ADR 0009) when the value's first same-line comment is one, else both <c>-1</c>.
/// <see cref="LineEnds"/> is <c>true</c> when nothing else follows on the line; <see cref="LineBreakEnd"/> is then after the line break.
/// </summary>
internal sealed record JsonValueTail(int End, int MarkerStart, int MarkerEnd, bool LineEnds, int LineBreakEnd)
{
    public bool HasMarker => MarkerStart >= 0;
}
