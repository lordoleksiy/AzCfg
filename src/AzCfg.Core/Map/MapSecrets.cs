namespace AzCfg.Core.Map;

/// <summary>
/// Secrets not referenced by App Configuration or bound apps (ADR 0023 D6); never "unused". <see cref="Unread"/> names the environments
/// and apps that could not be read: when it is not empty, listed secrets may be referenced there.
/// </summary>
public sealed record MapSecrets(IReadOnlyList<MapVault> Vaults, IReadOnlyList<string> Unread);
