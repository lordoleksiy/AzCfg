using System.Collections.Immutable;

namespace AzCfg.Ui.Application.State;

/// <summary>
/// The keys a user picked for one lane of one environment (ADR 0021 D3): keys only, never values, compared ordinal (as sync).
/// <see cref="Failed"/> marks keys whose last apply failed (412, refused write); a mark is cleared by a re-add or a removal.
/// </summary>
public sealed record SyncBasket(ImmutableHashSet<string> Keys, ImmutableHashSet<string> Failed)
{
    public static SyncBasket Empty { get; } = new(ImmutableHashSet.Create<string>(StringComparer.Ordinal), ImmutableHashSet.Create<string>(StringComparer.Ordinal));

    public bool IsEmpty => Keys.IsEmpty;

    /// <summary>Adds <paramref name="keys"/>; a key that was marked failed is unmarked.</summary>
    public SyncBasket Add(IEnumerable<string> keys)
    {
        var list = keys.ToList();
        return new(Keys.Union(list), Failed.Except(list));
    }

    /// <summary>Removes <paramref name="keys"/> and their failure marks; changes nothing on disk or in Azure.</summary>
    public SyncBasket Remove(IEnumerable<string> keys)
    {
        var list = keys.ToList();
        return new(Keys.Except(list), Failed.Except(list));
    }

    /// <summary>After apply: <paramref name="applied"/> keys leave, <paramref name="failed"/> keys of the basket stay marked, the others stay as they are.</summary>
    public SyncBasket AfterApply(IEnumerable<string> applied, IEnumerable<string> failed)
    {
        var keys = Keys.Except(applied);
        return new(keys, Failed.Union(failed).Intersect(keys));
    }
}
