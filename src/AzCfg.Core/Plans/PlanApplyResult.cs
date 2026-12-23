using AzCfg.Core.Sync;

namespace AzCfg.Core.Plans;

/// <summary>
/// Outcome of applying a plan file. <paramref name="Result"/> is <c>null</c> when a selected row was not ready or unchanged: then nothing was
/// written, and <paramref name="Check"/> says why. Otherwise <paramref name="Check"/> is the check made just before the write.
/// </summary>
public sealed record PlanApplyResult(PlanCheck Check, ApplyResult? Result);
