namespace AzCfg.Core.Plans;

/// <summary>
/// The state of the setting a row writes (the copy with the label it writes to). <paramref name="ETag"/> is set exactly when it exists.
/// <paramref name="Secret"/> = the secret the row names, for a delete the one the setting references; <c>null</c> without one.
/// </summary>
public sealed record PlanExpected(bool Exists, string? ETag = null, PlanExpectedSecret? Secret = null);
