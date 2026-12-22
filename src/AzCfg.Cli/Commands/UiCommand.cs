using AzCfg.Cli.Shortcuts;
using AzCfg.Ui;
using AzCfg.Ui.Hosting;
using Spectre.Console.Cli;

namespace AzCfg.Cli.Commands;

/// <summary>
/// <c>azcfg ui</c> (ADR 0016): a launcher, not a workflow command. Starts the local web UI on loopback, prints the login URL
/// (with <c>--json</c>: one line <c>{ "url": … }</c>) and keeps running until Ctrl+C. <c>--install-shortcut</c> / <c>--remove-shortcut</c>
/// (ADR 0023 D10) only manage the per-user launch shortcut and exit.
/// </summary>
public class UiCommand : AsyncCommand<UiSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, UiSettings settings, CancellationToken cancellationToken)
    {
        if (settings.InstallShortcut || settings.RemoveShortcut)
        {
            return RunShortcut(settings);
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        ConsoleCancelEventHandler onCancel = (_, e) =>
        {
            e.Cancel = true;
            stop.Cancel();
        };
        Console.CancelKeyPress += onCancel;
        try
        {
            await RunHostAsync(settings.ToHostOptions(), stop.Token);
            return 0;
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
        }
    }

    private int RunShortcut(UiSettings settings)
    {
        ShortcutResult result;
        try
        {
            var installer = CreateShortcutInstaller();
            result = settings.InstallShortcut ? installer.Install() : installer.Remove();
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            ErrorOutput.WriteLine(e.Message);
            return 1;
        }

        if (settings.Json)
        {
            Output.WriteLine(CliJson.Serialize(result));
        }
        else if (result.Action == ShortcutAction.NotInstalled)
        {
            Output.WriteLine("No shortcut was installed; nothing to remove.");
        }
        else
        {
            Output.WriteLine(result.Action == ShortcutAction.Installed ? "Shortcut installed:" : "Shortcut removed:");
            foreach (var path in result.Paths)
            {
                Output.WriteLine($"  {path}");
            }
        }

        return 0;
    }

    /// <summary>The installer of the current user, overridable so tests never touch the real Start menu, desktop or home.</summary>
    protected virtual IShortcutInstaller CreateShortcutInstaller() => ShortcutInstaller.Current();

    protected virtual TextWriter Output => Console.Out;

    protected virtual TextWriter ErrorOutput => Console.Error;

    /// <summary>The host start, overridable so tests do not open a socket.</summary>
    protected virtual Task RunHostAsync(UiHostOptions options, CancellationToken cancellationToken) =>
        UiHost.RunAsync(options, cancellationToken);
}
