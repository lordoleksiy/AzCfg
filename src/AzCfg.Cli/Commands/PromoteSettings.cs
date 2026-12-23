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

    [CommandOption("--changed")]
    [Description("Also take the keys whose value differs in TO. Secrets are compared by name, never by value; type a value to create the secret, or remove \"value\" to link to the secret of that name in the target vault.")]
    public bool Changed { get; init; }

    [CommandOption("--with-global")]
    [Description("Also take the global keys of FROM (missing in TO, and with --changed those that differ); they are planned as global keys and need the global confirmation.")]
    public bool WithGlobal { get; init; }

    [CommandOption("--delete")]
    [Description("Migration step 2: with FROM = ENV@REMOTE, delete from the app's settings the keys App Configuration already holds with the same value. The app restarts.")]
    public bool Delete { get; init; }

    [CommandOption("--plan [FILE]")]
    [Description("Do not apply: make a plan file of the transfer (checked again when it is applied with 'push --in FILE', completed in 'azcfg ui --review FILE'). Without FILE the plan JSON goes to stdout and nothing else does. Secret values are never in it. Works with --changed, --with-global and --key; not with --global, --delete, --in or env@remote. An existing FILE needs --yes.")]
    public FlagValue<string> Plan { get; init; } = new();

    public override bool QuietNotices => Json || (Plan.IsSet && Plan.Value is null);

    public override ValidationResult Validate()
    {
        if (Plan.IsSet && (Global || Delete || In is not null || Remote is not null || From.Contains('@', StringComparison.Ordinal) || To.Contains('@', StringComparison.Ordinal)))
        {
            return ValidationResult.Error("--plan makes a plan file of a transfer between App Configuration environments; it cannot be combined with --global, --delete, --in or an ENV@REMOTE side.");
        }

        if (Delete && (Global || In is not null))
        {
            return ValidationResult.Error("--delete removes migrated keys from the app; it cannot be combined with --global or --in.");
        }

        if (WithGlobal && Global)
        {
            return ValidationResult.Error("--with-global takes the global keys of FROM as they are; it cannot be combined with --global.");
        }

        if ((Changed || WithGlobal) && (Delete || From.Contains('@', StringComparison.Ordinal)))
        {
            return ValidationResult.Error("--changed and --with-global transfer between App Configuration environments; they do not work with FROM = ENV@REMOTE or --delete.");
        }

        return KeyFilter.Validate(Key);
    }
}
