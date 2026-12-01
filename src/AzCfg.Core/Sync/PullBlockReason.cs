namespace AzCfg.Core.Sync;

/// <summary>Why a pull wrote nothing (<see cref="PullResult.Blocked"/>; ADR 0017 D4, D5).</summary>
public enum PullBlockReason
{
    /// <summary>Local targets have unpushed changes (<see cref="PullResult.LocalChanges"/>); <c>--force</c> overwrites them.</summary>
    LocalChanges,

    /// <summary>The values file cannot be patched in place without losing content; <see cref="PullResult.BlockDetail"/> says why.</summary>
    TargetNotPatchable,

    /// <summary>A protected environment into a tracked <c>appsettings*.json</c> without the typed environment name.</summary>
    EnvironmentNotConfirmed,
}
