using AzCfg.Core.Sync;

namespace AzCfg.Ui.Application.Configuration;

/// <summary>
/// The remote side of one view load (ADR 0019): the remote configuration and, for the active environment, the diff and the sync
/// summary of the same read (<see cref="Diff"/> and <see cref="Summary"/> are <c>null</c> for any other environment).
/// </summary>
public sealed record RemoteSnapshot(RemoteConfig Config, ConfigDiff? Diff, SyncSummary? Summary);
