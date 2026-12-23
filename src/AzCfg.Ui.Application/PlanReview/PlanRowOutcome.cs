namespace AzCfg.Ui.Application.PlanReview;

/// <summary>What an apply did with a selected row.</summary>
public enum PlanRowOutcome
{
    Applied,

    /// <summary>A 412: the key changed in Azure between the check and the write.</summary>
    Conflict,
}
