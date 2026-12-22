using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;

namespace AzCfg.Cli.Commands;

/// <summary>Settings of <c>plan</c>: the global options plus the push mode for local files (ADR 0008).</summary>
public sealed class PlanSettings : GlobalSettings, IRemoteSettings
{
    [CommandOption("--delete")]
    [Description("Also delete remote keys that were deleted locally (default: add and update only).")]
    public bool Delete { get; init; }

    [CommandOption("--key <PATTERN>")]
    [Description("Plan only the keys matching the pattern (repeatable; * wildcard, optional global: prefix).")]
    public string[] Key { get; init; } = [];

    [CommandOption("--plain <KEY>")]
    [Description("Plan this new secret-like key of local.settings.json as a plain value instead of a new Key Vault secret (repeatable; * wildcard).")]
    public string[] Plain { get; init; } = [];

    [CommandOption("--remote <NAME>")]
    [Description("Use this remote (App Service / Function App bound with 'config set project.remote.<name>.<env>') instead of App Configuration; same as ENV@NAME.")]
    public string? Remote { get; init; }

    public override ValidationResult Validate() => KeyFilter.Validate(Key.Concat(Plain));
}
