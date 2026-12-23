using AzCfg.Core.Plans;
using AzCfg.Core.Sync;

namespace AzCfg.Ui.Application.PlanReview;

/// <summary>Words of the Review plan tab.</summary>
public static class PlanReviewText
{
    public static string Status(PlanStatus status) => status switch
    {
        PlanStatus.RequiresInput => "Needs input",
        PlanStatus.Blocked => "Blocked",
        PlanStatus.Ready => "Ready",
        _ => "No change",
    };

    /// <summary>What applying does with the secret of a row.</summary>
    public static string Action(SecretAction? action, PlanOperation operation) => (action, operation) switch
    {
        (SecretAction.NewSecret, _) => "Create secret",
        (SecretAction.NewVersion, _) => "New version of",
        (SecretAction.LinkExisting, _) or (_, PlanOperation.Reference) => "Link to existing secret",
        _ => "Secret",
    };

    public static string Outcome(PlanRowOutcome outcome) => outcome switch
    {
        PlanRowOutcome.Applied => "Applied",
        _ => "Not applied: changed in Azure meanwhile (412)",
    };

    /// <summary>How long ago the plan was made, in words ("12 minutes ago").</summary>
    public static string Age(DateTimeOffset createdAt, DateTimeOffset now)
    {
        var age = now - createdAt;
        if (age < TimeSpan.Zero || age < TimeSpan.FromMinutes(1))
        {
            return "just now";
        }

        return age.TotalHours < 1 ? Plural((int)age.TotalMinutes, "minute")
            : age.TotalDays < 1 ? Plural((int)age.TotalHours, "hour")
            : Plural((int)age.TotalDays, "day");

        static string Plural(int n, string unit) => $"{n} {unit}{(n == 1 ? string.Empty : "s")} ago";
    }
}
