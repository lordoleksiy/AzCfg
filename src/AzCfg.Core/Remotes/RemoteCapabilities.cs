namespace AzCfg.Core.Remotes;

/// <summary>What a remote provider supports; Core plans around missing capabilities (ADR 0014).</summary>
[Flags]
public enum RemoteCapabilities
{
    None = 0,
    Labels = 1,
    PerKeyConcurrency = 2,
    Delete = 4,
    KeyVaultReferences = 8,
    ServiceScopes = 16,
    RestartsOnWrite = 32,
}
