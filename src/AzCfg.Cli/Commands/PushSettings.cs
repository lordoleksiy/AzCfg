using System.ComponentModel;
using Spectre.Console.Cli;

namespace AzCfg.Cli.Commands;

public class PushSettings : GlobalSettings, IRemoteSettings
{
    [CommandOption("--confirm <ENV>")]
    [Description("Environment name confirming a push to a protected environment without prompting.")]
    public string? Confirm { get; init; }

    [CommandOption("--remote <NAME>")]
    [Description("Use this remote (App Service / Function App bound with 'config set project.remote.<name>.<env>') instead of App Configuration; same as ENV@NAME.")]
    public string? Remote { get; init; }
}
