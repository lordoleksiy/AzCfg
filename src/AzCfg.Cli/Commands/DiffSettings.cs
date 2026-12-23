using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;

namespace AzCfg.Cli.Commands;

/// <summary>Settings of <c>diff</c>: up to two sides (an environment name or <c>local</c>) plus <c>--same</c>, <c>--missing</c>, <c>--all</c> and <c>--services</c>.</summary>
public sealed class DiffSettings : GlobalSettings, IRemoteSettings
{
    [CommandArgument(0, "[left]")]
    [Description("First side: an environment name or 'local'. Alone, it is compared with the local files; omit both to compare local with the active environment.")]
    public string? Left { get; init; }

    [CommandArgument(1, "[right]")]
    [Description("Second side: an environment name or 'local'.")]
    public string? Right { get; init; }

    [CommandOption("--same")]
    [Description("Also show keys that are equal on both sides.")]
    public bool Same { get; init; }

    [CommandOption("--missing")]
    [Description("List keys that exist in some environments but not in others (requires --all).")]
    public bool Missing { get; init; }

    [CommandOption("--all")]
    [Description("With --missing: check every configured environment. Exit code 1 when a key is missing.")]
    public bool All { get; init; }

    [CommandOption("--secret-values")]
    [Description("Also compare the values of secrets that both environments hold: per key same, different or unreadable (by fingerprint; no value is shown). This READS those secrets (Key Vault Secrets User) and appears in the Key Vault logs.")]
    public bool SecretValues { get; init; }

    [CommandOption("--remote <NAME>")]
    [Description("Use this remote (App Service / Function App bound with 'config set project.remote.<name>.<env>') instead of App Configuration; same as ENV@NAME.")]
    public string? Remote { get; init; }

    [CommandOption("--services [NAMES]")]
    [Description("Compare all environments for every service in the stores, or only for NAMES (comma-separated; 'global' is one). Needs no bound project. Without NAMES also lists secrets that nothing references.")]
    public FlagValue<string> Services { get; init; } = new();

    /// <summary>The names given to <c>--services</c>; <c>null</c> = every service.</summary>
    public IReadOnlyList<string>? ServiceNames =>
        Services.Value?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is { Length: > 0 } names ? names : null;

    public override ValidationResult Validate()
    {
        if (Services.IsSet && (Left is not null || Right is not null || Missing || All || Remote is not null || Env is not null))
        {
            return ValidationResult.Error("--services compares every environment and takes no sides, --env, --missing, --all or --remote. Separate several names with commas.");
        }

        if (SecretValues && (Services.IsSet || Missing || Remote is not null))
        {
            return ValidationResult.Error("--secret-values compares the secrets of two environments; it does not work with --services, --missing or --remote.");
        }

        if (Missing != All)
        {
            return ValidationResult.Error("--missing and --all go together: use 'azcfg diff --missing --all'.");
        }

        return Missing && (Left is not null || Right is not null)
            ? ValidationResult.Error("--missing --all checks every environment and takes no sides.")
            : ValidationResult.Success();
    }
}
