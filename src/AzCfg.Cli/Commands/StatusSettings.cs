using System.ComponentModel;
using Spectre.Console.Cli;

namespace AzCfg.Cli.Commands;

/// <summary>Settings of <c>status</c>: the global options (<c>--env</c> picks another environment than the active one) and <c>--check</c>.</summary>
public sealed class StatusSettings : GlobalSettings, IRemoteSettings
{
    [CommandOption("--check")]
    [Description("Check configuration health instead (sign-in, environment access, local targets, Key Vault references, missing keys); ignores --env, exits 1 on errors.")]
    public bool Check { get; init; }

    [CommandOption("--remote <NAME>")]
    [Description("Use this remote (App Service / Function App bound with 'config set project.remote.<name>.<env>') instead of App Configuration; same as ENV@NAME.")]
    public string? Remote { get; init; }
}
