namespace AzCfg.Ui.Application.State;

/// <summary>A lane of the Sync basket (ADR 0021 D3). Migrate is not a lane: it stays its own two-step view.</summary>
public enum SyncLane
{
    /// <summary>⇡ local files → the active environment.</summary>
    Push,

    /// <summary>✎ the environment's draft → that environment.</summary>
    Edits,

    /// <summary>⇣ the active environment → local files.</summary>
    Pull,
}
