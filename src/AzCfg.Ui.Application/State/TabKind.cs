namespace AzCfg.Ui.Application.State;

public enum TabKind
{
    Welcome,
    Project,
    Settings,
    Map,

    /// <summary>The Review plan tab (ADR 0024 D7): a plan file or a transfer made in Compare.</summary>
    PlanReview,
}
