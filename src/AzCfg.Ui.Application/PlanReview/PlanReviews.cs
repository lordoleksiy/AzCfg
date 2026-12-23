using AzCfg.Ui.Application.State;

namespace AzCfg.Ui.Application.PlanReview;

/// <summary>
/// The open Review plan tabs of the circuit (scoped), by <see cref="TabDescriptor.PlanId"/>. The state of a tab that was closed is dropped
/// with its typed values; an unloaded tab (too many open) keeps it.
/// </summary>
public sealed class PlanReviews : IDisposable
{
    private readonly Dictionary<string, PlanReviewState> _states = new(StringComparer.Ordinal);
    private readonly HashSet<string> _seenOpen = new(StringComparer.Ordinal);
    private readonly TabsState _tabs;

    public PlanReviews(TabsState tabs)
    {
        _tabs = tabs;
        _tabs.Changed += Prune;
    }

    /// <summary>Raised when a state was replaced by <see cref="Add"/>.</summary>
    public event Action<string>? Replaced;

    public PlanReviewState? Find(string? id) => id is not null && _states.TryGetValue(id, out var state) ? state : null;

    /// <summary>Registers <paramref name="state"/>, replacing (and clearing) the state of the same plan: opening a plan again starts over.</summary>
    public void Add(PlanReviewState state)
    {
        if (_states.TryGetValue(state.Id, out var old))
        {
            old.ClearInputs();
        }

        _states[state.Id] = state;
        _seenOpen.Remove(state.Id);
        Replaced?.Invoke(state.Id);
    }

    private void Prune()
    {
        var open = _tabs.Tabs.Where(t => t.Descriptor.Kind == TabKind.PlanReview).Select(t => t.Descriptor.PlanId).ToHashSet(StringComparer.Ordinal);
        _seenOpen.UnionWith(open.Where(id => id is not null).Select(id => id!));
        foreach (var id in _states.Keys.Where(k => !open.Contains(k) && _seenOpen.Contains(k)).ToList())
        {
            _states[id].ClearInputs();
            _states.Remove(id);
            _seenOpen.Remove(id);
        }
    }

    public void Dispose()
    {
        _tabs.Changed -= Prune;
        foreach (var state in _states.Values)
        {
            state.ClearInputs();
        }

        _states.Clear();
    }
}
