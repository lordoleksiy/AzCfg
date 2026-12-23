using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Plans;

namespace AzCfg.Ui.Application.PlanReview;

/// <summary>
/// The state of one Review plan tab, in the memory of the circuit only. Typed values are <see cref="SecretString"/>s in <see cref="Inputs"/>:
/// they are not rendered back, never persisted or logged, and dropped by <see cref="ClearInputs"/> (after an apply and when the tab closes).
/// A plan file on disk is never rewritten: <see cref="File"/> is the plan in memory, with the rows the person planned again.
/// </summary>
public sealed class PlanReviewState
{
    private readonly Dictionary<ScopedKey, PlanInput> _inputs = [];
    private readonly Dictionary<ScopedKey, PlanRowOutcome> _outcomes = [];
    private readonly Dictionary<ScopedKey, PlanReviewRow> _applied = [];
    private HashSet<ScopedKey> _selected = [];

    private PlanReviewState(string id, PlanOrigin origin, string title)
    {
        Id = id;
        Origin = origin;
        Title = title;
    }

    public string Id { get; }

    public PlanOrigin Origin { get; }

    public string Title { get; }

    /// <summary>The name of the plan file; <c>null</c> for a transfer.</summary>
    public string? FileName { get; private init; }

    /// <summary>Why the plan could not be opened; the other properties are empty then.</summary>
    public string? Error { get; private set; }

    public ProjectBinding? Binding { get; private set; }

    public PlanFile? File { get; private set; }

    public PlanCheck? Check { get; private set; }

    /// <summary>Why the last check or apply failed (shown in the tab, never a value).</summary>
    public string? CheckError { get; set; }

    /// <summary>One line about the last apply (nothing written, N applied).</summary>
    public string? ApplyMessage { get; set; }

    public IReadOnlySet<ScopedKey> Selected => _selected;

    public IReadOnlyDictionary<ScopedKey, PlanInput> Inputs => _inputs;

    public IReadOnlyDictionary<ScopedKey, PlanRowOutcome> Outcomes => _outcomes;

    /// <summary>The rows this tab wrote, as they were written (never a secret value).</summary>
    public IReadOnlyDictionary<ScopedKey, PlanReviewRow> Applied => _applied;

    public static PlanReviewState FromFile(string id, string title, string fileName, ProjectBinding binding, PlanFile file) =>
        new(id, PlanOrigin.File, title) { FileName = fileName, Binding = binding, File = file };

    public static PlanReviewState FromTransfer(string id, string title, ProjectBinding binding, PlanFile file) =>
        new(id, PlanOrigin.Transfer, title) { Binding = binding, File = file };

    public static PlanReviewState Failed(string id, string title, string fileName, string error) =>
        new(id, PlanOrigin.File, title) { FileName = fileName, Error = error };

    /// <summary>Keeps the new check and updates the selection (<see cref="PlanReviewSelection.After"/>).</summary>
    public void SetCheck(PlanCheck check)
    {
        _selected = PlanReviewSelection.After(Origin, Check, check, _selected);
        Check = check;
        CheckError = null;
    }

    public void SetBinding(ProjectBinding binding) => Binding = binding;

    public void SetFile(PlanFile file) => File = file;

    public void Select(ScopedKey id, bool selected)
    {
        if (selected && Check?.Rows.Any(r => r.Id == id && r.Status == PlanStatus.Ready) == true)
        {
            _selected.Add(id);
        }
        else if (!selected)
        {
            _selected.Remove(id);
        }
    }

    public void SelectAll(bool selected) =>
        _selected = selected && Check is { } check ? [.. check.Rows.Where(r => r.Status == PlanStatus.Ready).Select(r => r.Id)] : [];

    public void SetInput(ScopedKey id, PlanInput input) => _inputs[id] = input;

    public bool RemoveInput(ScopedKey id) => _inputs.Remove(id);

    public void ClearInputs() => _inputs.Clear();

    /// <summary>Adds the outcome of one apply; <paramref name="written"/> is the check it was made from. Earlier applies of the tab stay.</summary>
    public void SetOutcomes(IEnumerable<KeyValuePair<ScopedKey, PlanRowOutcome>> outcomes, PlanCheck written)
    {
        foreach (var (id, outcome) in outcomes)
        {
            _outcomes[id] = outcome;
            if (outcome == PlanRowOutcome.Applied && written.Rows.FirstOrDefault(r => r.Id == id) is { } row)
            {
                _applied[id] = PlanReviewRows.Row(row) with { Applied = true };
            }
        }
    }
}
