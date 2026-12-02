using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using AzCfg.Core.Mapping;
using AzCfg.Core.Model;

namespace AzCfg.Infrastructure.Local;

/// <summary>
/// In-place patch of a nested JSON file (ADR 0017 D4): the file is edited as text, so comments, formatting, key order,
/// trailing commas, the BOM, line breaks and <c>//@global</c> markers (ADR 0009) of every key the patch does not name stay
/// byte-identical.
/// <list type="bullet">
/// <item>A set key that exists is updated in place (a value that already reads the same is left as written; a number or
/// boolean stays unquoted when the new value is one). Its marker follows <see cref="LocalValue.Scope"/>.</item>
/// <item>A new key is appended at the end of its deepest existing parent, creating missing parents, with the indentation of
/// its siblings (or the file's indent unit); a global one gets <c>//@global</c> (<c>/*@global*/</c> when the line goes on).</item>
/// <item>A removed key loses its line (or its span on a shared line); an object or array left empty by removals is removed
/// too; the comma of the new last member follows the object's trailing-comma style. Removing a key that is missing or is an
/// object/array is a no-op.</item>
/// <item>Array elements can be updated, removed from the end, or appended at the next index; anything that would renumber
/// elements throws.</item>
/// </list>
/// Keys match ignoring case, as configuration does. Before returning, the result is re-parsed and its flattened keys,
/// values and markers are compared with the expected ones; any mismatch throws, so a caller never writes a wrong file.
/// </summary>
internal sealed partial class JsonPatcher
{
    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];
    private static readonly JsonSerializerOptions StringOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly byte[] _text;
    private readonly JsonSyntaxNode _root;
    private readonly JsonTextLayout _layout;
    private readonly HashSet<JsonSyntaxItem> _removed = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<JsonSyntaxItem, LocalValue> _replacements = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<JsonSyntaxNode, JsonNewNode> _appends = new(ReferenceEqualityComparer.Instance);
    private readonly List<JsonTextEdit> _edits = [];

    private JsonPatcher(byte[] text, JsonSyntaxNode root)
    {
        _text = text;
        _root = root;
        _layout = new JsonTextLayout(text, root);
    }

    /// <summary>Whether <paramref name="file"/> (raw bytes, BOM allowed) can be patched; the reason never contains a value.</summary>
    public static PatchCheck Check(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);

        try
        {
            JsonSyntaxParser.Parse(StripBom(file));
            return PatchCheck.Ok;
        }
        catch (InvalidDataException ex)
        {
            return PatchCheck.Blocked(ex.Message);
        }
    }

    /// <summary>
    /// Applies <paramref name="patch"/> to <paramref name="file"/> (raw bytes) and returns the new bytes, or the same array
    /// when nothing changes. Throws <see cref="InvalidOperationException"/> (value-free message) when the file cannot be patched
    /// or a key conflicts with the file's structure, and <see cref="ArgumentException"/> for an invalid or duplicate key.
    /// </summary>
    public static byte[] Apply(byte[] file, LocalPatch patch)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(patch);

        var hasBom = file.AsSpan().StartsWith(Bom);
        var text = StripBom(file);
        var patcher = new JsonPatcher(text, Parse(text));
        var result = patcher.Patch(patch);
        if (result is null)
        {
            return file;
        }

        patcher.Verify(result, patch);
        return hasBom ? [.. Bom, .. result] : result;
    }

    private static byte[] StripBom(byte[] file) => file.AsSpan().StartsWith(Bom) ? file[Bom.Length..] : file;

    private static JsonSyntaxNode Parse(byte[] text)
    {
        try
        {
            return JsonSyntaxParser.Parse(text);
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidOperationException($"The file cannot be patched in place: {ex.Message}.");
        }
    }

    private byte[]? Patch(LocalPatch patch)
    {
        var setKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in patch.Set)
        {
            ArgumentNullException.ThrowIfNull(value);
            if (!setKeys.Add(value.Key))
            {
                throw new ArgumentException($"Duplicate key '{value.Key}' in the patch.", nameof(patch));
            }

            LocateSet(value);
        }

        foreach (var key in patch.Remove.Where(k => !setKeys.Contains(k)))
        {
            if (Locate(KeyMapper.ToLocalJsonPath(key)) is { Value.IsContainer: false } item)
            {
                _removed.Add(item);
            }
        }

        Prune(_root);
        Generate(_root, "");
        return _edits.Count == 0 ? null : Splice();
    }

    private void LocateSet(LocalValue value)
    {
        var segments = KeyMapper.ToLocalJsonPath(value.Key);
        var node = _root;
        for (var i = 0; i < segments.Count; i++)
        {
            var item = Find(node, segments[i]);
            if (item is null)
            {
                if (node.IsArray && !TryIndex(segments[i], out _))
                {
                    throw new InvalidOperationException(
                        $"Key '{value.Key}' cannot be set: '{string.Join(':', segments.Take(i))}' is an array in the file.");
                }

                if (!_appends.TryGetValue(node, out var added))
                {
                    _appends[node] = added = new JsonNewNode();
                }

                added.Add(segments, i, value);
                return;
            }

            if (i == segments.Count - 1)
            {
                if (item.Value.IsContainer)
                {
                    throw new InvalidOperationException($"Key '{value.Key}' cannot be set: it is an object or array in the file.");
                }

                _replacements[item] = value;
                return;
            }

            if (!item.Value.IsContainer)
            {
                throw new InvalidOperationException(
                    $"Key '{value.Key}' cannot be set: '{string.Join(':', segments.Take(i + 1))}' is a value in the file.");
            }

            node = item.Value;
        }
    }

    private JsonSyntaxItem? Locate(IReadOnlyList<string> segments)
    {
        var node = _root;
        JsonSyntaxItem? item = null;
        foreach (var segment in segments)
        {
            item = node.IsContainer ? Find(node, segment) : null;
            if (item is null)
            {
                return null;
            }

            node = item.Value;
        }

        return item;
    }

    private static JsonSyntaxItem? Find(JsonSyntaxNode node, string segment) => node.IsArray
        ? TryIndex(segment, out var index) && index < node.Items.Count ? node.Items[index] : null
        : node.Items.FirstOrDefault(i => string.Equals(i.Name, segment, StringComparison.OrdinalIgnoreCase));

    private static bool TryIndex(string segment, out int index) =>
        int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out index);

    /// <summary>Marks every non-root object/array whose items are all removed (and gains none) as removed itself.</summary>
    private void Prune(JsonSyntaxNode node)
    {
        foreach (var item in node.Items.Where(i => i.Value.IsContainer && !_removed.Contains(i)))
        {
            Prune(item.Value);
            if (item.Value.Items.Count > 0 && item.Value.Items.All(_removed.Contains) && !_appends.ContainsKey(item.Value))
            {
                _removed.Add(item);
            }
        }
    }

    private void Generate(JsonSyntaxNode node, string path)
    {
        var items = node.Items;
        var kept = items.Where(i => !_removed.Contains(i)).ToList();
        var added = _appends.TryGetValue(node, out var a) ? Ordered(node, a, kept, path) : [];
        var last = items.Count > 0 ? items[^1] : null;
        var trailingComma = last is not null && _layout.CommaAfter(last.Value.End) >= 0;
        var anchor = kept.Count > 0 ? kept[^1] : null;
        if (node.IsArray && !items.Take(kept.Count).SequenceEqual(kept))
        {
            throw new InvalidOperationException($"Removing an element of the array '{path}' would renumber the elements after it.");
        }

        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            if (_removed.Contains(item))
            {
                var (start, end) = RemovalRange(item);
                Edit(start, end, "");
                continue;
            }

            if (ReferenceEquals(item, anchor))
            {
                var comma = _layout.CommaAfter(item.Value.End);
                if (added.Count > 0 && comma < 0)
                {
                    Edit(item.Value.End, item.Value.End, ",");
                }
                else if (added.Count == 0 && !trailingComma && comma >= 0 && !ReferenceEquals(item, last))
                {
                    Edit(comma, comma + 1, "");
                }
            }

            if (_replacements.TryGetValue(item, out var value))
            {
                Replace(item.Value, value);
            }
            else if (item.Value.IsContainer)
            {
                Generate(item.Value, Child(path, item.Name ?? index.ToString(CultureInfo.InvariantCulture)));
            }
        }

        if (added.Count > 0)
        {
            Append(node, anchor, added, trailingComma);
        }
    }

    /// <summary>The new children of <paramref name="node"/> in output order; for an array, checks they extend it without gaps.</summary>
    private static IReadOnlyList<(string Name, JsonNewNode Node)> Ordered(
        JsonSyntaxNode node, JsonNewNode added, List<JsonSyntaxItem> kept, string path)
    {
        if (!node.IsArray)
        {
            return added.Children;
        }

        if (kept.Count != node.Items.Count)
        {
            throw new InvalidOperationException($"Elements of the array '{path}' cannot be added and removed in one patch.");
        }

        var ordered = added.Children.OrderBy(c => int.Parse(c.Name, CultureInfo.InvariantCulture)).ToList();
        for (var i = 0; i < ordered.Count; i++)
        {
            if (int.Parse(ordered[i].Name, CultureInfo.InvariantCulture) != node.Items.Count + i)
            {
                throw new InvalidOperationException($"Key '{Child(path, ordered[i].Name)}' would leave a gap in the array '{path}'.");
            }
        }

        return ordered;
    }

    private (int Start, int End) RemovalRange(JsonSyntaxItem item)
    {
        var tail = _layout.TailOf(item.Value.End);
        var comma = _layout.CommaAfter(item.Value.End);
        if (_layout.OnlyWhitespaceBefore(item.Start) && tail.LineEnds && comma < tail.End)
        {
            return (_layout.LineStart(item.Start), tail.LineBreakEnd);
        }

        var start = item.Start;
        while (start > 0 && _text[start - 1] is (byte)' ' or (byte)'\t')
        {
            start--;
        }

        return (start, Math.Max(tail.End, comma + 1));
    }

    private void Replace(JsonSyntaxNode node, LocalValue value)
    {
        if (!ReadsAs(node.Kind, node.Text, value.Value))
        {
            Edit(node.Start, node.End, Literal(node, value.Value));
        }

        var tail = _layout.TailOf(node.End);
        if (value.Scope == ConfigScope.Global && !tail.HasMarker)
        {
            var next = _layout.SkipSpaces(node.End);
            var at = next < _text.Length && _text[next] == ',' ? next + 1 : node.End;
            Edit(at, at, _layout.RestOfLineEmpty(at) ? " //@global" : " /*@global*/");
        }
        else if (value.Scope == ConfigScope.Service && tail.HasMarker)
        {
            Edit(tail.MarkerStart, tail.MarkerEnd, "");
        }
    }

    private void Append(JsonSyntaxNode node, JsonSyntaxItem? anchor, IReadOnlyList<(string Name, JsonNewNode Node)> added, bool trailingComma)
    {
        var newLine = _layout.NewLine;
        var text = new StringBuilder();
        if (anchor is not null)
        {
            var tail = _layout.TailOf(anchor.Value.End);
            if (tail.LineEnds)
            {
                var indent = _layout.IndentOf(anchor.Start) + (_layout.OnlyWhitespaceBefore(anchor.Start) ? "" : _layout.IndentUnit);
                for (var i = 0; i < added.Count; i++)
                {
                    text.Append(newLine).Append(indent).Append(Member(node, added[i], indent))
                        .Append(i < added.Count - 1 || trailingComma ? "," : "").Append(LineMarker(added[i].Node));
                }
            }
            else
            {
                for (var i = 0; i < added.Count; i++)
                {
                    text.Append(' ').Append(InlineMember(node, added[i]))
                        .Append(i < added.Count - 1 || trailingComma ? "," : "").Append(InlineMarker(added[i].Node));
                }
            }

            Edit(tail.End, tail.End, text.ToString());
            return;
        }

        var close = node.End - 1;
        var parentIndent = _layout.IndentOf(node.Start);
        var childIndent = parentIndent + _layout.IndentUnit;
        for (var i = 0; i < added.Count; i++)
        {
            text.Append(childIndent).Append(Member(node, added[i], childIndent))
                .Append(i < added.Count - 1 ? "," : "").Append(LineMarker(added[i].Node)).Append(newLine);
        }

        if (_layout.OnlyWhitespaceBefore(close) && _layout.LineStart(close) > node.Start)
        {
            var lineStart = _layout.LineStart(close);
            Edit(lineStart, lineStart, text.ToString());
        }
        else
        {
            Edit(close, close, newLine + text + parentIndent);
        }
    }

    private string Member(JsonSyntaxNode parent, (string Name, JsonNewNode Node) child, string indent) =>
        (parent.IsArray ? "" : Quote(child.Name) + ": ") + MultiLineValue(child.Node, indent);

    private string MultiLineValue(JsonNewNode node, string indent)
    {
        if (node.Value is { } value)
        {
            return Quote(value.Value);
        }

        var inner = indent + _layout.IndentUnit;
        var text = new StringBuilder("{");
        for (var i = 0; i < node.Children.Count; i++)
        {
            var (name, child) = node.Children[i];
            text.Append(_layout.NewLine).Append(inner).Append(Quote(name)).Append(": ").Append(MultiLineValue(child, inner))
                .Append(i < node.Children.Count - 1 ? "," : "").Append(LineMarker(child));
        }

        return text.Append(_layout.NewLine).Append(indent).Append('}').ToString();
    }

    private static string InlineMember(JsonSyntaxNode parent, (string Name, JsonNewNode Node) child) =>
        (parent.IsArray ? "" : Quote(child.Name) + ": ") + InlineValue(child.Node);

    private static string InlineValue(JsonNewNode node) => node.Value is { } value
        ? Quote(value.Value)
        : "{ " + string.Join(' ', node.Children.Select((c, i) =>
            Quote(c.Name) + ": " + InlineValue(c.Node) + (i < node.Children.Count - 1 ? "," : "") + InlineMarker(c.Node))) + " }";

    private static string LineMarker(JsonNewNode node) => node.Value?.Scope == ConfigScope.Global ? " //@global" : "";

    private static string InlineMarker(JsonNewNode node) => node.Value?.Scope == ConfigScope.Global ? " /*@global*/" : "";

    private static string Quote(string value) => JsonSerializer.Serialize(value, StringOptions);

    /// <summary>A number or boolean stays unquoted when the new value is one of the same kind; anything else is a string.</summary>
    private static string Literal(JsonSyntaxNode node, string value) => node.Kind switch
    {
        JsonTokenType.Number when JsonNumber().IsMatch(value) => value,
        JsonTokenType.True or JsonTokenType.False when bool.TryParse(value, out var b) => b ? "true" : "false",
        _ => Quote(value),
    };

    /// <summary>
    /// Whether a scalar of <paramref name="kind"/> reading as <paramref name="current"/> already equals <paramref name="expected"/>:
    /// ordinal, except that a JSON literal <c>true</c>/<c>false</c> (read by configuration as <c>True</c>/<c>False</c>) matches
    /// either case. A JSON string is always compared exactly.
    /// </summary>
    private static bool ReadsAs(JsonTokenType kind, string? current, string? expected) =>
        string.Equals(current, expected, StringComparison.Ordinal)
        || (kind is JsonTokenType.True or JsonTokenType.False && bool.TryParse(expected, out var b) && b == (kind == JsonTokenType.True));

    private static string Child(string path, string segment) => path.Length == 0 ? segment : path + ":" + segment;

    private void Edit(int start, int end, string text) => _edits.Add(new JsonTextEdit(start, end, text, _edits.Count));

    private byte[] Splice()
    {
        using var output = new MemoryStream(_text.Length + 256);
        var position = 0;
        // At one position, inserts go before a deletion that starts there (the output is the same either way, and a deletion
        // first would leave the insert behind the cursor).
        foreach (var edit in _edits.OrderBy(e => e.Start).ThenBy(e => e.Start == e.End ? 0 : 1).ThenBy(e => e.Order))
        {
            if (edit.Start < position)
            {
                throw new InvalidOperationException("The file cannot be patched in place: the patch overlaps itself.");
            }

            output.Write(_text, position, edit.Start - position);
            output.Write(Encoding.UTF8.GetBytes(edit.Text));
            position = edit.End;
        }

        output.Write(_text, position, _text.Length - position);
        return output.ToArray();
    }

    /// <summary>Re-parses <paramref name="result"/> and checks its keys, values and markers are exactly the expected ones.</summary>
    private void Verify(byte[] result, LocalPatch patch)
    {
        var setKeys = patch.Set.Select(v => v.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var expected = Flatten(_root).ToDictionary(p => p.Key, p => p.Value.Text, StringComparer.OrdinalIgnoreCase);
        var markers = new HashSet<string>(JsonProjection.ReadGlobalMarkers(Encoding.UTF8.GetString(_text)), StringComparer.OrdinalIgnoreCase);
        foreach (var key in patch.Remove.Where(k => !setKeys.Contains(k)))
        {
            expected.Remove(key);
            markers.Remove(key);
        }

        foreach (var value in patch.Set)
        {
            expected[value.Key] = value.Value;
            if (value.Scope == ConfigScope.Global)
            {
                markers.Add(value.Key);
            }
            else
            {
                markers.Remove(value.Key);
            }
        }

        var actual = Flatten(Parse(result));
        var actualMarkers = JsonProjection.ReadGlobalMarkers(Encoding.UTF8.GetString(result));
        var same = actual.Count == expected.Count
            && actual.All(p => expected.TryGetValue(p.Key, out var v) && ReadsAs(p.Value.Kind, p.Value.Text, v))
            && markers.SetEquals(actualMarkers);
        if (!same)
        {
            throw new InvalidOperationException("The file cannot be patched in place: the patched file would not read as expected.");
        }
    }

    /// <summary>Scalar leaves by configuration path (ignoring case).</summary>
    private static Dictionary<string, JsonSyntaxNode> Flatten(JsonSyntaxNode root)
    {
        var values = new Dictionary<string, JsonSyntaxNode>(StringComparer.OrdinalIgnoreCase);
        Walk(root, "");
        return values;

        void Walk(JsonSyntaxNode node, string path)
        {
            for (var i = 0; i < node.Items.Count; i++)
            {
                var item = node.Items[i];
                var key = Child(path, item.Name ?? i.ToString(CultureInfo.InvariantCulture));
                if (item.Value.IsContainer)
                {
                    Walk(item.Value, key);
                }
                else
                {
                    values[key] = item.Value;
                }
            }
        }
    }

    [GeneratedRegex(@"^-?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][+-]?[0-9]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex JsonNumber();
}
