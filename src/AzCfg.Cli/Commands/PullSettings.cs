using System.ComponentModel;
using Spectre.Console.Cli;

namespace AzCfg.Cli.Commands;

public class PullSettings : GlobalSettings, IRemoteSettings
{
    [CommandOption("--force")]
    [Description("Overwrite local changes that have not been pushed.")]
    public bool Force { get; init; }

    [CommandOption("--service <NAME>")]
    [Description("Bind a not-yet-bound project to this service without detecting it. A bound project keeps its service (change it with: config set project.service).")]
    public string? Service { get; init; }

    [CommandOption("--confirm <ENV>")]
    [Description("Environment name confirming, without prompting, that a protected environment is written to local files (its secrets, or its values into a tracked appsettings*.json).")]
    public string? Confirm { get; init; }

    [CommandOption("--remote <NAME>")]
    [Description("Use this remote (App Service / Function App bound with 'config set project.remote.<name>.<env>') instead of App Configuration; same as ENV@NAME.")]
    public string? Remote { get; init; }
}
