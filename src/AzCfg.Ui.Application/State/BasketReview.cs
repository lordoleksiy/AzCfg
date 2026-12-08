namespace AzCfg.Ui.Application.State;

/// <summary>
/// A lane's review against its basket (ADR 0021 D3), from the keys a fresh plan changes: an empty basket preselects every change
/// (1.3.0 behaviour); a non-empty one preselects only its keys, counts the changes <see cref="Outside"/> it and lists its keys the plan
/// no longer changes as <see cref="Stale"/>. Keys compare ordinal, as sync does.
/// </summary>
public sealed record BasketReview(bool UsesBasket, IReadOnlySet<string> Preselected, IReadOnlyList<string> Outside, IReadOnlyList<string> Stale)
{
    public static BasketReview From(IEnumerable<string> changedKeys, SyncBasket basket)
    {
        ArgumentNullException.ThrowIfNull(basket);

        var changed = changedKeys.Distinct(StringComparer.Ordinal).ToList();
        if (basket.IsEmpty)
        {
            return new BasketReview(false, changed.ToHashSet(StringComparer.Ordinal), [], []);
        }

        var preselected = changed.Where(basket.Keys.Contains).ToHashSet(StringComparer.Ordinal);
        var stale = basket.Keys.Where(k => !changed.Contains(k, StringComparer.Ordinal)).Order(StringComparer.Ordinal).ToList();
        return new BasketReview(true, preselected, [.. changed.Where(k => !basket.Keys.Contains(k))], stale);
    }
}
