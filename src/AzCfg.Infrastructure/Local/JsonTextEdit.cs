namespace AzCfg.Infrastructure.Local;

/// <summary>
/// Replaces bytes <see cref="Start"/>..<see cref="End"/> (exclusive; equal for an insert) with <see cref="Text"/>.
/// <see cref="Order"/> keeps inserts at the same position in the order they were made.
/// </summary>
internal sealed record JsonTextEdit(int Start, int End, string Text, int Order);
