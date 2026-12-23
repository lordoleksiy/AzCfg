namespace AzCfg.Core.Plans;

/// <summary>State of a Key Vault secret, never its value. <paramref name="Exists"/> is <c>null</c> when the vault could not be listed.</summary>
public sealed record PlanExpectedSecret(string Name, bool? Exists, DateTimeOffset? UpdatedOn = null);
