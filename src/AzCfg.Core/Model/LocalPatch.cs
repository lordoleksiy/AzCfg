namespace AzCfg.Core.Model;

/// <summary>
/// An in-place edit of a patchable local target (ADR 0017 D4): managed keys to set and managed keys to remove. Keys not
/// listed are unmanaged and stay untouched. Values are <see cref="LocalValue"/>s, so <see cref="object.ToString"/> never
/// prints one.
/// </summary>
public sealed record LocalPatch(IReadOnlyList<LocalValue> Set, IReadOnlyList<string> Remove);
