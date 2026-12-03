namespace AzCfg.Cli.Commands;

/// <summary>Settings with <c>--remote &lt;name&gt;</c>: use that App Service / Function App remote (ADR 0014 amendment 2) instead of App Configuration.</summary>
public interface IRemoteSettings
{
    string? Remote { get; }
}
