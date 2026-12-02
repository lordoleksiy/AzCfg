namespace AzCfg.Infrastructure.Local;

/// <summary>
/// A member of a JSON object (<see cref="Name"/> set, <see cref="Start"/> at the name's opening quote) or an element of an array
/// (<see cref="Name"/> <c>null</c>, <see cref="Start"/> = the value's start).
/// </summary>
internal sealed record JsonSyntaxItem(string? Name, int Start, JsonSyntaxNode Value);
