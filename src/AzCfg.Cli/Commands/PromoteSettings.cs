using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;

namespace AzCfg.Cli.Commands;

public sealed class PromoteSettings : PushSettings
{
    [CommandArgument(0, "<FROM>")]
    [Description("Environment to take new keys from; ENV@REMOTE takes the settings of an App Service / Function App (migration step 1).")]
    public string From { get; init; } = "";

    [CommandArgument(1, "<TO>")]
    [Description("Environment to add the keys to.")]
    public string To { get; init; } = "";

    [CommandOption("--in <FILE>")]
    [Description("Plan and apply this edited promote JSON instead of opening the editor.")]
    public string? In { get; init; }

    [CommandOption("--key <PATTERN>")]
    [Description("Promote only the keys matching the pattern (repeatable; * wildcard). With --delete: remove only these keys.")]
    public string[] Key { get; init; } = [];

    [CommandOption("--global")]
    [Description("Promote the keys into the global scope (shared by every service; needs the global confirmation).")]
    public bool Global { get; init; }

    [CommandOption("--delete")]
    [Description("Migration step 2: with FROM = ENV@REMOTE, delete from the app's settings the keys App Configuration already holds with the same value. The app restarts.")]
    public bool Delete { get; init; }

    public override ValidationResult Validate()
    {
        if (Delete && (Global || In is not null))
        {
            return ValidationResult.Error("--delete removes migrated keys from the app; it cannot be combined with --global or --in.");
        }

        return KeyFilter.Validate(Key);
    }
}
