namespace AzCfg.Core.Sync;

/// <summary>Everything a view needs from one remote read (ADR 0019): the remote configuration, the three-way diff and the sync status.</summary>
public sealed record SyncInspection(RemoteConfig Remote, ConfigDiff Diff, SyncSummary Summary);
