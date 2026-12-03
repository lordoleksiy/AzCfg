namespace AzCfg.Core.Remotes;

/// <summary>Kind of remote configuration source (ADR 0014). A Function App is <see cref="AppServiceSettings"/> (same ARM API).</summary>
public enum RemoteKind
{
    AppConfiguration,
    AppServiceSettings,
}
