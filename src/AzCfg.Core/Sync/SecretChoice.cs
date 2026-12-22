using AzCfg.Core.Model;

namespace AzCfg.Core.Sync;

/// <summary>
/// The user's choice for a new secret of a push from local files (ADR 0018 amendment 2, B3): <paramref name="LinkTo"/> = the name or
/// absolute <c>https</c> URI of an existing secret to reference; <c>null</c> = write the local value to Key Vault even when a known
/// secret has the same value.
/// </summary>
public sealed record SecretChoice(string Key, ConfigScope Scope, string? LinkTo = null);
