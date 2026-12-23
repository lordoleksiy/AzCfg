namespace AzCfg.Core.Sync;

/// <summary>
/// <paramref name="SecretValues"/>: also compare the values of keys that are secrets in both environments, by fingerprint (ADR 0024 D8). It
/// reads those secrets, so it is used only on an explicit request.
/// </summary>
public sealed record CompareOptions(bool SecretValues = false);
