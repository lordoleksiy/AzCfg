namespace AzCfg.Core.Security;

/// <summary>The process-lifetime cache of Key Vault secret fingerprints (ADR 0019 amendment); the UI's Refresh clears it.</summary>
public interface ISecretFingerprintCache
{
    /// <summary>Forgets every cached fingerprint, so the next read gets every secret again.</summary>
    void Clear();
}
