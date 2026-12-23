using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using AzCfg.Core.Model;

namespace AzCfg.Core.Plans;

/// <summary>
/// Strict JSON reader and writer of <see cref="PlanFile"/> (ADR 0024 D1, D2). <c>version</c> is checked first; then an unknown or duplicate
/// property, a missing required one, a null where it is not allowed, an integer for an enum or a duplicate row is refused. Enums are camelCase.
/// <c>status</c> and <c>reason</c> are ignored on input. Messages name the JSON path or the key, never a value (and never the text of a
/// <see cref="JsonException"/>, which may quote the input).
/// </summary>
public static class PlanFileSerializer
{
    private static readonly JsonDocumentOptions ReadOptions = new() { MaxDepth = 16 };

    private static readonly JsonWriterOptions WriteOptions = new()
    {
        Indented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Throws <see cref="PlanFileException"/> naming the JSON path or the key, never a value.</summary>
    public static PlanFile Read(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, ReadOptions);
        }
        catch (JsonException e)
        {
            var where = e.LineNumber is { } line ? $" (line {line + 1}, position {(e.BytePositionInLine ?? 0) + 1})" : "";
            throw new PlanFileException($"The plan file is not valid JSON{where}.");
        }

        using (document)
        {
            var root = document.RootElement;
            CheckVersion(root);
            var file = Bind(root);
            PlanFileValidator.Validate(file);
            return file;
        }
    }

    /// <summary>Indented JSON (LF line endings); throws <see cref="PlanFileException"/> for a value in a sensitive row or any rule of the reader.</summary>
    public static string Write(PlanFile file)
    {
        PlanFileValidator.Validate(file);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, WriteOptions))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", PlanFile.Version);
            writer.WriteString("createdAt", Format(file.CreatedAt));
            writer.WriteString("service", file.Service);
            if (file.Source is { } source)
            {
                WriteSide(writer, "source", source);
            }

            WriteSide(writer, "target", file.Target);
            writer.WriteStartArray("changes");
            foreach (var row in file.Changes)
            {
                WriteRow(writer, row);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    private static void CheckVersion(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new PlanFileException("The plan file must be a JSON object.");
        }

        if (!root.TryGetProperty("version", out var version))
        {
            throw new PlanFileException("'version' is missing.");
        }

        if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number))
        {
            throw new PlanFileException("'version' must be an integer.");
        }

        if (number != PlanFile.Version)
        {
            throw new PlanFileException($"Plan file version {number} is not supported; this azcfg reads version {PlanFile.Version}.");
        }
    }

    private static PlanFile Bind(JsonElement root)
    {
        var top = new PlanJsonObject(root, "$", "version", "createdAt", "service", "source", "target", "changes");
        var created = top.RequiredString("createdAt");
        if (!DateTimeOffset.TryParse(created, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var createdAt))
        {
            throw new PlanFileException("'$.createdAt' must be a date and time such as 2026-12-23T12:00:00Z.");
        }

        var changes = top.Required("changes");
        if (changes.ValueKind != JsonValueKind.Array)
        {
            throw new PlanFileException("'$.changes' must be an array.");
        }

        List<PlanFileRow> rows = [];
        foreach (var element in changes.EnumerateArray())
        {
            rows.Add(BindRow(element, $"$.changes[{rows.Count}]"));
        }

        return new(
            createdAt,
            top.RequiredString("service"),
            top.OptionalObject("source") is { } source ? BindSide(source, "$.source") : null,
            BindSide(top.Required("target"), "$.target"),
            rows);
    }

    private static PlanFileSide BindSide(JsonElement element, string path)
    {
        var side = new PlanJsonObject(element, path, "environment", "store", "label");
        var store = side.RequiredString("store");
        return Uri.TryCreate(store, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            ? new(side.RequiredString("environment"), uri, side.OptionalString("label"))
            : throw new PlanFileException($"'{side.Child("store")}' must be an absolute https URI.");
    }

    private static PlanFileRow BindRow(JsonElement element, string path)
    {
        var row = new PlanJsonObject(element, path, "key", "scope", "operation", "sensitive", "value", "secretName", "vault", "expected", "sourceEtag", "status", "reason");
        var operation = ReadEnum<PlanOperation>(row, "operation");
        if (operation == PlanOperation.Set ? !row.Has("value") : row.Has("value"))
        {
            throw new PlanFileException(operation == PlanOperation.Set
                ? $"'{path}.value' is missing; write null when the value is not known yet."
                : $"'{path}.value' is not allowed in a '{Name(operation)}' row.");
        }

        var key = row.RequiredString("key");
        var scope = ReadEnum<ConfigScope>(row, "scope");
        var value = row.Has("value") ? row.String("value", row.Required("value")) : null;
        Ignored(row, "status");
        Ignored(row, "reason");
        return new(key, scope, operation, BindExpected(row.Required("expected"), row.Child("expected")))
        {
            Value = value,
            Sensitive = row.OptionalBool("sensitive") ?? false,
            SecretName = row.OptionalString("secretName"),
            Vault = row.OptionalString("vault"),
            SourceETag = row.OptionalString("sourceEtag"),
        };
    }

    private static PlanExpected BindExpected(JsonElement element, string path)
    {
        var expected = new PlanJsonObject(element, path, "exists", "etag", "secret");
        PlanExpectedSecret? secret = null;
        if (expected.OptionalObject("secret") is { } secretElement)
        {
            var s = new PlanJsonObject(secretElement, expected.Child("secret"), "name", "exists", "updatedOn");
            DateTimeOffset? updated = null;
            if (s.OptionalString("updatedOn") is { } text)
            {
                updated = DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
                    ? parsed
                    : throw new PlanFileException($"'{s.Child("updatedOn")}' must be a date and time such as 2026-11-02T08:14:00Z.");
            }

            secret = new(s.RequiredString("name"), s.OptionalBool("exists"), updated);
        }

        return new(expected.RequiredBool("exists"), expected.OptionalString("etag"), secret);
    }

    /// <summary>The value must be a string or null; its text is ignored on input.</summary>
    private static void Ignored(PlanJsonObject row, string name)
    {
        if (row.Has(name))
        {
            _ = row.String(name, row.Required(name));
        }
    }

    private static T ReadEnum<T>(PlanJsonObject row, string name)
        where T : struct, Enum
    {
        var text = row.RequiredString(name);
        foreach (var value in System.Enum.GetValues<T>())
        {
            if (Name(value) == text)
            {
                return value;
            }
        }

        throw new PlanFileException($"'{row.Child(name)}' has an unknown value.");
    }

    private static string Name<T>(T value)
        where T : struct, Enum
    {
        var name = value.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    private static void WriteSide(Utf8JsonWriter writer, string name, PlanFileSide side)
    {
        writer.WriteStartObject(name);
        writer.WriteString("environment", side.Environment);
        writer.WriteString("store", side.Store.AbsoluteUri.TrimEnd('/'));
        if (side.Label is not null)
        {
            writer.WriteString("label", side.Label);
        }

        writer.WriteEndObject();
    }

    private static void WriteRow(Utf8JsonWriter writer, PlanFileRow row)
    {
        writer.WriteStartObject();
        writer.WriteString("key", row.Key);
        writer.WriteString("scope", Name(row.Scope));
        writer.WriteString("operation", Name(row.Operation));
        if (row.Sensitive)
        {
            writer.WriteBoolean("sensitive", true);
        }

        if (row.Operation == PlanOperation.Set)
        {
            writer.WriteString("value", row.Value);
        }

        if (row.SecretName is not null)
        {
            writer.WriteString("secretName", row.SecretName);
        }

        if (row.Vault is not null)
        {
            writer.WriteString("vault", row.Vault);
        }

        writer.WriteStartObject("expected");
        writer.WriteBoolean("exists", row.Expected.Exists);
        if (row.Expected.ETag is not null)
        {
            writer.WriteString("etag", row.Expected.ETag);
        }

        if (row.Expected.Secret is { } secret)
        {
            writer.WriteStartObject("secret");
            writer.WriteString("name", secret.Name);
            if (secret.Exists is { } exists)
            {
                writer.WriteBoolean("exists", exists);
            }

            if (secret.UpdatedOn is { } updated)
            {
                writer.WriteString("updatedOn", Format(updated));
            }

            writer.WriteEndObject();
        }

        writer.WriteEndObject();
        if (row.SourceETag is not null)
        {
            writer.WriteString("sourceEtag", row.SourceETag);
        }

        if (row.Status is { } status)
        {
            writer.WriteString("status", Name(status));
        }

        if (row.Reason is { } reason)
        {
            writer.WriteString("reason", Name(reason));
        }

        writer.WriteEndObject();
    }

    private static string Format(DateTimeOffset value)
    {
        var utc = value.ToUniversalTime();
        return utc.ToString(utc.Ticks % TimeSpan.TicksPerSecond == 0 ? "yyyy-MM-dd'T'HH:mm:ss'Z'" : "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture);
    }
}
