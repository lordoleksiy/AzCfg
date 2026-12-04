using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AzCfg.Infrastructure.Local;

/// <summary>
/// Parses JSON with comments and trailing commas (as <c>Microsoft.Extensions.Configuration.Json</c> accepts it) into
/// <see cref="JsonSyntaxNode"/>s with byte spans, for in-place patching. Throws <see cref="InvalidDataException"/> with a
/// value-free reason for a file the patcher cannot round-trip: invalid UTF-8 or JSON, a root that is not an object,
/// duplicate keys (ignoring case, as configuration does, also when one is flat <c>A:B</c> and the other nested).
/// </summary>
internal static class JsonSyntaxParser
{
    private static readonly JsonReaderOptions Options = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Parses <paramref name="utf8"/> (no BOM) and returns the root object.</summary>
    public static JsonSyntaxNode Parse(byte[] utf8)
    {
        ArgumentNullException.ThrowIfNull(utf8);

        try
        {
            _ = StrictUtf8.GetCharCount(utf8);
        }
        catch (DecoderFallbackException)
        {
            throw new InvalidDataException("it is not UTF-8 text");
        }

        try
        {
            var reader = new Utf8JsonReader(utf8, Options);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                throw new InvalidDataException("its root is not a JSON object");
            }

            var root = ParseValue(ref reader, []);
            while (reader.Read())
            {
                // Validates that nothing but trivia follows the root.
            }

            EnsureUniqueKeys(root);
            return root;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(ex.LineNumber is { } line
                ? string.Create(CultureInfo.InvariantCulture, $"it is not valid JSON (line {line + 1})")
                : "it is not valid JSON");
        }
    }

    /// <summary>
    /// A flat <c>"A:B"</c> property and a nested <c>"A": { "B": .. }</c> may both exist (ADR 0019 D2), but the same configuration
    /// key must not be written twice, whichever form it takes.
    /// </summary>
    private static void EnsureUniqueKeys(JsonSyntaxNode root)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Walk(root, "");

        void Walk(JsonSyntaxNode node, string path)
        {
            for (var i = 0; i < node.Items.Count; i++)
            {
                var item = node.Items[i];
                var key = path.Length == 0 ? item.Name ?? i.ToString(CultureInfo.InvariantCulture) : path + ":" + (item.Name ?? i.ToString(CultureInfo.InvariantCulture));
                if (item.Value.IsContainer)
                {
                    Walk(item.Value, key);
                }
                else if (!keys.Add(key))
                {
                    throw new InvalidDataException($"the key '{key}' appears more than once");
                }
            }
        }
    }

    private static JsonSyntaxNode ParseValue(ref Utf8JsonReader reader, List<string> path)
    {
        var start = (int)reader.TokenStartIndex;
        switch (reader.TokenType)
        {
            case JsonTokenType.StartObject:
                {
                    var items = new List<JsonSyntaxItem>();
                    var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                    {
                        var itemStart = (int)reader.TokenStartIndex;
                        var name = reader.GetString()!;
                        path.Add(name);
                        if (!names.Add(name))
                        {
                            throw new InvalidDataException($"the key '{string.Join(':', path)}' appears more than once");
                        }

                        reader.Read();
                        items.Add(new JsonSyntaxItem(name, itemStart, ParseValue(ref reader, path)));
                        path.RemoveAt(path.Count - 1);
                    }

                    return new JsonSyntaxNode(JsonTokenType.StartObject, start, (int)reader.TokenStartIndex + 1, null, items);
                }

            case JsonTokenType.StartArray:
                {
                    var items = new List<JsonSyntaxItem>();
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    {
                        path.Add(items.Count.ToString(CultureInfo.InvariantCulture));
                        var value = ParseValue(ref reader, path);
                        items.Add(new JsonSyntaxItem(null, value.Start, value));
                        path.RemoveAt(path.Count - 1);
                    }

                    return new JsonSyntaxNode(JsonTokenType.StartArray, start, (int)reader.TokenStartIndex + 1, null, items);
                }

            case JsonTokenType.String:
                return new JsonSyntaxNode(reader.TokenType, start, start + reader.ValueSpan.Length + 2, reader.GetString(), []);
            case JsonTokenType.Number:
                return new JsonSyntaxNode(reader.TokenType, start, start + reader.ValueSpan.Length, Encoding.UTF8.GetString(reader.ValueSpan), []);
            case JsonTokenType.True:
                return new JsonSyntaxNode(reader.TokenType, start, start + reader.ValueSpan.Length, bool.TrueString, []);
            case JsonTokenType.False:
                return new JsonSyntaxNode(reader.TokenType, start, start + reader.ValueSpan.Length, bool.FalseString, []);
            case JsonTokenType.Null:
                return new JsonSyntaxNode(reader.TokenType, start, start + reader.ValueSpan.Length, null, []);
            default:
                throw new InvalidDataException("it is not valid JSON");
        }
    }
}
