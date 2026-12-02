using System.Text;

namespace AzCfg.Infrastructure.Local;

/// <summary>
/// Byte-level layout queries over valid JSON text (lines, indentation, commas, same-line comments) for
/// <see cref="JsonPatcher"/>. The text must already have been accepted by <see cref="JsonSyntaxParser"/>.
/// </summary>
internal sealed class JsonTextLayout
{
    private const string DefaultIndentUnit = "  ";

    private readonly byte[] _text;

    public JsonTextLayout(byte[] text, JsonSyntaxNode root)
    {
        _text = text;
        var crlf = text.AsSpan().IndexOf("\r\n"u8) >= 0;
        NewLine = crlf ? "\r\n" : text.AsSpan().IndexOf((byte)'\n') >= 0 ? "\n" : Environment.NewLine;
        IndentUnit = root.Items.Where(i => OnlyWhitespaceBefore(i.Start)).Select(i => IndentOf(i.Start)).FirstOrDefault(i => i.Length > 0)
            ?? DefaultIndentUnit;
    }

    /// <summary>The file's line break (<c>\r\n</c> when it has any), or <see cref="Environment.NewLine"/> for a single-line file.</summary>
    public string NewLine { get; }

    /// <summary>The indentation of the root's first member on its own line, else two spaces.</summary>
    public string IndentUnit { get; }

    public int LineStart(int position)
    {
        while (position > 0 && _text[position - 1] != '\n')
        {
            position--;
        }

        return position;
    }

    public bool OnlyWhitespaceBefore(int position)
    {
        for (var i = LineStart(position); i < position; i++)
        {
            if (!IsSpace(_text[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The spaces and tabs that start the line containing <paramref name="position"/>.</summary>
    public string IndentOf(int position)
    {
        var start = LineStart(position);
        var end = start;
        while (end < _text.Length && IsSpace(_text[end]))
        {
            end++;
        }

        return Encoding.UTF8.GetString(_text, start, end - start);
    }

    public int SkipSpaces(int position)
    {
        while (position < _text.Length && IsSpace(_text[position]))
        {
            position++;
        }

        return position;
    }

    /// <summary>Whether only spaces/tabs stand between <paramref name="position"/> and the end of its line.</summary>
    public bool RestOfLineEmpty(int position)
    {
        var next = SkipSpaces(position);
        return next >= _text.Length || _text[next] is (byte)'\r' or (byte)'\n';
    }

    /// <summary>Position of the comma that follows the value ending at <paramref name="valueEnd"/> (across trivia), or <c>-1</c>.</summary>
    public int CommaAfter(int valueEnd)
    {
        var position = valueEnd;
        while (position < _text.Length)
        {
            var b = _text[position];
            if (b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
            {
                position++;
            }
            else if (StartsWith(position, "//"u8))
            {
                var end = _text.AsSpan(position).IndexOf((byte)'\n');
                position = end < 0 ? _text.Length : position + end + 1;
            }
            else if (StartsWith(position, "/*"u8))
            {
                var end = _text.AsSpan(position + 2).IndexOf("*/"u8);
                position = end < 0 ? _text.Length : position + 2 + end + 2;
            }
            else
            {
                return b == ',' ? position : -1;
            }
        }

        return -1;
    }

    /// <summary>Scans the comma and comments that follow a value on its own line (see <see cref="JsonValueTail"/>).</summary>
    public JsonValueTail TailOf(int valueEnd)
    {
        var position = valueEnd;
        var end = valueEnd;
        var comma = false;
        var firstComment = true;
        int markerStart = -1, markerEnd = -1;
        while (true)
        {
            var next = SkipSpaces(position);
            if (next < _text.Length && _text[next] == ',' && !comma)
            {
                comma = true;
                position = end = next + 1;
                continue;
            }

            if (StartsWith(next, "//"u8))
            {
                var lineEnd = _text.AsSpan(next).IndexOf((byte)'\n') is var i and >= 0 ? next + i : _text.Length;
                var contentEnd = lineEnd > next && _text[lineEnd - 1] == '\r' ? lineEnd - 1 : lineEnd;
                CheckMarker(next + 2, contentEnd, position, contentEnd);
                end = contentEnd;
                break;
            }

            if (StartsWith(next, "/*"u8))
            {
                var close = _text.AsSpan(next + 2).IndexOf("*/"u8);
                if (close < 0 || _text.AsSpan(next, close + 4).IndexOf((byte)'\n') >= 0)
                {
                    break;
                }

                var commentEnd = next + 2 + close + 2;
                CheckMarker(next + 2, commentEnd - 2, position, commentEnd);
                position = end = commentEnd;
                continue;
            }

            break;
        }

        var after = SkipSpaces(end);
        var lineEnds = after >= _text.Length || _text[after] is (byte)'\r' or (byte)'\n';
        var lineBreakEnd = after >= _text.Length ? _text.Length
            : _text[after] == '\r' && after + 1 < _text.Length && _text[after + 1] == '\n' ? after + 2
            : after + 1;
        return new JsonValueTail(end, markerStart, markerEnd, lineEnds, lineBreakEnd);

        void CheckMarker(int contentStart, int contentEnd, int whitespaceStart, int commentEnd)
        {
            if (firstComment && Encoding.UTF8.GetString(_text, contentStart, contentEnd - contentStart).Trim() == "@global")
            {
                markerStart = whitespaceStart;
                markerEnd = commentEnd;
            }

            firstComment = false;
        }
    }

    private bool StartsWith(int position, ReadOnlySpan<byte> prefix) =>
        position + prefix.Length <= _text.Length && _text.AsSpan(position, prefix.Length).SequenceEqual(prefix);

    private static bool IsSpace(byte b) => b is (byte)' ' or (byte)'\t';
}
