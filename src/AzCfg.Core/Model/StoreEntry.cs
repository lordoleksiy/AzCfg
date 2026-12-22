namespace AzCfg.Core.Model;

/// <summary>An entry read without naming a service: <see cref="Service"/> is its key prefix, <c>null</c> for the global scope.</summary>
public sealed record StoreEntry(string? Service, ConfigEntry Entry);
