using System.Text.Json;

namespace AzCfg.Infrastructure.Local;

/// <summary>
/// A JSON value of a parsed file with its byte span (<see cref="Start"/> inclusive, <see cref="End"/> exclusive, relative to
/// the UTF-8 text without BOM). <see cref="Kind"/> is the value's first token (<see cref="JsonTokenType.StartObject"/>,
/// <see cref="JsonTokenType.StartArray"/> or a scalar). <see cref="Text"/> is a scalar's configuration value (what
/// <c>Microsoft.Extensions.Configuration.Json</c> reads: the unescaped string, a number's raw text, <c>True</c>/<c>False</c>),
/// <c>null</c> for <c>null</c> and containers. <see cref="Items"/> are a container's members/elements in file order.
/// </summary>
internal sealed record JsonSyntaxNode(JsonTokenType Kind, int Start, int End, string? Text, IReadOnlyList<JsonSyntaxItem> Items)
{
    public bool IsContainer => Kind is JsonTokenType.StartObject or JsonTokenType.StartArray;

    public bool IsArray => Kind == JsonTokenType.StartArray;
}
