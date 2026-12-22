using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using AzCfg.Core.Model;

namespace AzCfg.Cli;

/// <summary>Serializes use-case result records for <c>--json</c> output (camelCase, secrets redacted by their converter).</summary>
public static class CliJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase), new ConfigValueJsonConverter() },
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { OmitAbsentMetadata } },
    };

    /// <summary>Like <see cref="Options"/>, plus <see cref="SecretLikeMasking"/>: plain values of secret-like keys print as <c>"***"</c>.</summary>
    private static readonly JsonSerializerOptions MaskedOptions = new(Options)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { OmitAbsentMetadata, SecretLikeMasking.Modifier } },
    };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    /// <summary>For plan and diff output (ADR 0018 amendment 1, A1): masks plain values under <c>SecretLikeKey</c> keys, on every side.</summary>
    public static string SerializeMasked<T>(T value) => JsonSerializer.Serialize(value, MaskedOptions);

    /// <summary>ADR 0018 amendment 1, A3: <c>contentType</c> and <c>tags</c> of a <see cref="ConfigEntry"/> are omitted when the setting has none.</summary>
    private static void OmitAbsentMetadata(JsonTypeInfo info)
    {
        if (info.Type != typeof(ConfigEntry))
        {
            return;
        }

        foreach (var property in info.Properties.Where(p => p.Name is "contentType" or "tags"))
        {
            property.ShouldSerialize = (_, value) => value is not null;
        }
    }
}
