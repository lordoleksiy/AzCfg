using AzCfg.Core.Mapping;
using AzCfg.Core.Plans;
using AzCfg.Ui.Application.Security;

namespace AzCfg.Ui.Application.PlanReview;

/// <summary>Maps a <see cref="PlanCheck"/> to the rows and groups of the tab (ADR 0024 D7): needs input first, then blocked, ready, no change, and last what was applied.</summary>
public static class PlanReviewRows
{
    private static readonly PlanStatus[] Order = [PlanStatus.RequiresInput, PlanStatus.Blocked, PlanStatus.Ready, PlanStatus.NoChange];

    private const string NotSet = "(not set)";

    /// <param name="check">The rows as they are now.</param>
    /// <param name="applied">The rows this tab wrote (<see cref="PlanReviewState.Applied"/>), shown as they were written.</param>
    public static IReadOnlyList<PlanReviewGroup> Group(PlanCheck check, IReadOnlyDictionary<ScopedKey, PlanReviewRow>? applied = null)
    {
        ArgumentNullException.ThrowIfNull(check);
        var rows = check.Rows.Select(r => applied?.GetValueOrDefault(r.Id) ?? Row(r)).ToList();
        IEnumerable<PlanReviewGroup> groups =
        [
            .. Order.Select(s => new PlanReviewGroup(s, PlanReviewText.Status(s), [.. rows.Where(r => !r.Applied && r.Status == s)])),
            new PlanReviewGroup(PlanStatus.NoChange, PlanReviewText.Outcome(PlanRowOutcome.Applied), [.. rows.Where(r => r.Applied)]),
        ];
        return [.. groups.Where(g => g.Rows.Count > 0)];
    }

    public static PlanReviewRow Row(PlanCheckRow row)
    {
        var current = row.Current is null ? NotSet : row.Sensitive || row.Current.IsSecret ? SecretPolicy.Mask : row.Current.Plain ?? NotSet;
        var next = row.Operation switch
        {
            PlanOperation.Delete => "(deleted)",
            _ when row.Sensitive => SecretPolicy.Mask,
            _ => row.Value,
        };
        return new PlanReviewRow(row.Id, row.Operation, row.Status, row.Reason, row.Message, row.Sensitive, current, next, row.SecretName, row.Vault, row.SecretAction, row.CanKeepPlain);
    }
}
