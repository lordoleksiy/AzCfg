using System.Text.Json;

namespace AzCfg.Core.Plans;

/// <summary>
/// One JSON object read strictly: unknown and duplicate properties are refused, values are typed. A <c>null</c> counts as absent for an
/// optional property. Messages name the path and the property, never a value.
/// </summary>
internal sealed class PlanJsonObject
{
    private readonly Dictionary<string, JsonElement> _properties = new(StringComparer.Ordinal);

    public PlanJsonObject(JsonElement element, string path, params string[] known)
    {
        Path = path;
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new PlanFileException($"'{path}' must be an object.");
        }

        foreach (var property in element.EnumerateObject())
        {
            if (!known.Contains(property.Name, StringComparer.Ordinal))
            {
                throw new PlanFileException($"'{path}' has an unknown property{Named(property.Name)}.");
            }

            if (!_properties.TryAdd(property.Name, property.Value))
            {
                throw new PlanFileException($"'{path}' has the property '{property.Name}' twice.");
            }
        }
    }

    public string Path { get; }

    public bool Has(string name) => _properties.ContainsKey(name);

    public JsonElement Required(string name) =>
        _properties.TryGetValue(name, out var value) ? value : throw new PlanFileException($"'{Child(name)}' is missing.");

    public string RequiredString(string name) => String(name, Required(name)) ?? throw new PlanFileException($"'{Child(name)}' must not be null.");

    public bool RequiredBool(string name) => Required(name).ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => throw new PlanFileException($"'{Child(name)}' must be true or false."),
    };

    public string? OptionalString(string name) => _properties.TryGetValue(name, out var value) ? String(name, value) : null;

    public bool? OptionalBool(string name) => !_properties.TryGetValue(name, out var value) || value.ValueKind == JsonValueKind.Null
        ? null
        : value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : throw new PlanFileException($"'{Child(name)}' must be true or false.");

    public JsonElement? OptionalObject(string name) => _properties.TryGetValue(name, out var value) && value.ValueKind != JsonValueKind.Null ? value : null;

    /// <summary>A string, or <c>null</c> for JSON null; used where null is meaningful.</summary>
    public string? String(string name, JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Null => null,
        _ => throw new PlanFileException($"'{Child(name)}' must be a string."),
    };

    public string Child(string name) => $"{Path}.{name}";

    private static string Named(string name) => name.Length is > 0 and <= 40 && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ? $" '{name}'" : "";
}
