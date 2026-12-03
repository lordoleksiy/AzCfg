namespace AzCfg.Ui.Application.Sync;

public enum PushOrigin
{
    LocalFiles,
    Draft,

    /// <summary>A migration step (copy App Settings into App Configuration, or remove migrated keys from the app).</summary>
    Migration,
}
