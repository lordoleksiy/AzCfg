namespace AzCfg.Ui.Application.State;

public enum SyncView
{
    Push,
    Pull,
    Draft,

    /// <summary>Migration of App Settings into App Configuration (ADR 0014 amendment 3).</summary>
    Migrate,
}
