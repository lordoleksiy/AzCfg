using System.ComponentModel;
using AzCfg.Ui.Hosting;
using Spectre.Console;
using Spectre.Console.Cli;

namespace AzCfg.Cli.Commands;

/// <summary>
/// Options of <c>azcfg ui [PATH]</c> (ADR 0016): the UI host options plus the global <c>--json</c>. <c>PATH</c> (1.4.1) defaults to
/// the current directory; an explicit one must exist.
/// </summary>
public sealed class UiSettings : GlobalSettings
{
    [CommandArgument(0, "[PATH]")]
    [Description("Folder (or .csproj / solution) to open; default: the current directory when it is a .NET folder, else the last workspace.")]
    public string? Path { get; init; }

    [CommandOption("--port <PORT>")]
    [Description("Loopback port to listen on (default: a free port chosen by the OS).")]
    public int Port { get; init; }

    [CommandOption("--no-browser")]
    [Description("Only print the login URL; do not open the browser.")]
    public bool NoBrowser { get; init; }

    [CommandOption("--demo [MODE]")]
    [Description("Run on an in-memory demo world instead of Azure: 'full' (default) or 'empty'.")]
    public FlagValue<string>? Demo { get; init; }

    [CommandOption("--review <FILE>")]
    [Description("Open the Review plan tab with this plan file (made with 'promote --plan' or 'edit --plan'); also works in --demo and in an instance that is already running.")]
    public string? Review { get; init; }

    [CommandOption("--install-shortcut")]
    [Description("Create a per-user shortcut that runs 'azcfg ui' (Start menu and desktop on Windows, ~/.local/share/applications on Linux, ~/Applications on macOS), then exit.")]
    public bool InstallShortcut { get; init; }

    [CommandOption("--remove-shortcut")]
    [Description("Remove the shortcut made by --install-shortcut (none present is not an error), then exit.")]
    public bool RemoveShortcut { get; init; }

    /// <summary>The demo variant, or null when <c>--demo</c> is not given; a bare <c>--demo</c> means <c>full</c>.</summary>
    public string? DemoMode => Demo is { IsSet: true } ? Demo.Value ?? "full" : null;

    public override ValidationResult Validate()
    {
        if (Port is < 0 or > 65535)
            return ValidationResult.Error("--port must be between 0 and 65535.");
        if (Review is not null && (InstallShortcut || RemoveShortcut))
            return ValidationResult.Error("--review cannot be combined with --install-shortcut or --remove-shortcut.");
        if (Review is not null && !File.Exists(Review))
            return ValidationResult.Error($"Plan file '{Review}' does not exist.");
        if (InstallShortcut && RemoveShortcut)
            return ValidationResult.Error("--install-shortcut and --remove-shortcut cannot be used together.");
        if ((InstallShortcut || RemoveShortcut) && (Path is not null || Port != 0 || NoBrowser || Demo is { IsSet: true }))
            return ValidationResult.Error("--install-shortcut and --remove-shortcut take no PATH, --port, --no-browser or --demo.");
        if (DemoMode is not (null or "full" or "empty"))
            return ValidationResult.Error("--demo must be 'full' or 'empty'.");
        if (Path is not null && !Directory.Exists(Path) && !File.Exists(Path))
            return ValidationResult.Error($"PATH '{Path}' does not exist.");
        return ValidationResult.Success();
    }

    public UiHostOptions ToHostOptions() => new()
    {
        Port = Port,
        NoBrowser = NoBrowser,
        Json = Json,
        Demo = DemoMode,
        Open = System.IO.Path.GetFullPath(Path ?? Directory.GetCurrentDirectory()),
        OpenIsDefault = Path is null,
        Review = Review is null ? null : System.IO.Path.GetFullPath(Review),
    };
}
