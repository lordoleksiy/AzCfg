using System.Text.Json;
using System.Text.Json.Serialization;
using AzCfg.Core.Model;

namespace AzCfg.Cli;

/// <summary>
/// Writes a <see cref="ConfigValue"/> for <c>--json</c> (the abstract record would otherwise serialize as <c>{}</c>): a plain value as a string,
/// a Key Vault reference as <c>{"secretUri": ...}</c>, a resolved secret as the reference plus the redacted <c>"***"</c> value. Write-only.
/// </summary>
public sealed class ConfigValueJsonConverter : JsonConverter<ConfigValue>
{
    public override ConfigValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        throw new NotSupportedException("ConfigValue is only written to --json output.");

    public override void Write(Utf8JsonWriter writer, ConfigValue value, JsonSerializerOptions options)
    {
        switch (value)
        {
            case ConfigValue.Plain plain:
                writer.WriteStringValue(plain.Value);
                break;
            case ConfigValue.KeyVaultRef reference:
                writer.WriteStartObject();
                writer.WriteString("secretUri", reference.SecretUri.ToString());
                writer.WriteEndObject();
                break;
            case ConfigValue.ResolvedSecret resolved:
                writer.WriteStartObject();
                writer.WriteString("secretUri", resolved.SecretUri.ToString());
                writer.WritePropertyName("value");
                JsonSerializer.Serialize(writer, resolved.Value, options);
                writer.WriteEndObject();
                break;
            default:
                throw new NotSupportedException($"Unknown config value {value.GetType().Name}.");
        }
    }
}
