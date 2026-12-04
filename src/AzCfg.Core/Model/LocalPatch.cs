namespace AzCfg.Core.Model;

/// <summary>
/// An in-place edit of a patchable local target (ADR 0017 D4): managed keys to set and managed keys to remove. Keys not
/// listed are unmanaged and stay untouched. Values are <see cref="LocalValue"/>s, so <see cref="object.ToString"/> never
/// prints one.
/// </summary>
public sealed record LocalPatch(IReadOnlyList<LocalValue> Set, IReadOnlyList<string> Remove)
{
    /// <summary>The stamp the caller read (ADR 0019); when set and the file differs, <c>PatchAsync</c> throws <see cref="InvalidOperationException"/> naming the file and writes nothing.</summary>
    public LocalFileStamp? ExpectedStamp { get; init; }
}
