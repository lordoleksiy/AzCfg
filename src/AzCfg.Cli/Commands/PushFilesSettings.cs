using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;

namespace AzCfg.Cli.Commands;

/// <summary>Settings of <c>push</c>: the push options plus the push mode for local files (ADR 0008) and the key selection (ADR 0013).</summary>
public sealed class PushFilesSettings : PushSettings
{
    [CommandOption("--delete")]
    [Description("Also delete remote keys that were deleted locally (default: add and update only).")]
    public bool Delete { get; init; }

    [CommandOption("--key <PATTERN>")]
    [Description("Push only the keys matching the pattern (repeatable; * wildcard, optional global: prefix).")]
    public string[] Key { get; init; } = [];

    [CommandOption("--plain <KEY>")]
    [Description("Push this new secret-like key of local.settings.json as a plain value instead of a new Key Vault secret (repeatable; * wildcard). With --in: store the value you type for this key as a plain setting.")]
    public string[] Plain { get; init; } = [];

    [CommandOption("--in <FILE>")]
    [Description("Apply a plan file made with 'promote --plan' or 'edit --plan' instead of the local files: it is checked against Azure now, missing values are asked for (secrets hidden), then the usual confirmations. --key narrows to some rows; nothing is written unless every selected row is ready.")]
    public string? In { get; init; }

    [CommandOption("--force")]
    [Description("With --key: keep the local value of selected keys that also changed remotely (active environment only).")]
    public bool Force { get; init; }

    public override ValidationResult Validate()
    {
        if (In is not null && (Delete || Force || Remote is not null))
        {
            return ValidationResult.Error("--in applies a plan file as it is; it cannot be combined with --delete, --force or --remote.");
        }

        return Force && Key.Length == 0 ? ValidationResult.Error("--force needs --key (it resolves conflicts of the selected keys).") : KeyFilter.Validate(Key.Concat(Plain));
    }
}
