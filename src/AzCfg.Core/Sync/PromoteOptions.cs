namespace AzCfg.Core.Sync;

/// <summary>
/// Which keys a transfer between environments takes besides the missing service keys (ADR 0018 amendment 2, B5):
/// <paramref name="IncludeChanged"/> = keys that differ in the target; <paramref name="IncludeGlobal"/> = the source's own global keys.
/// </summary>
public sealed record PromoteOptions(bool IncludeChanged = false, bool IncludeGlobal = false);
