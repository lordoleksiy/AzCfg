using AzCfg.Ui.Application.Launch;
using AzCfg.Ui.Hosting;

namespace AzCfg.Ui;

/// <summary>Entry point for hosts that embed the UI (the <c>azcfg ui</c> command); <c>Program</c> stays for <c>dotnet run</c>.</summary>
public static class UiHost
{
    /// <summary>
    /// Builds the UI host and runs it until <paramref name="ct"/> is cancelled. The login URL (with the one-time token) is
    /// printed to the console by the host: as a bare URL, or as one JSON line when <see cref="UiHostOptions.Json"/> is set.
    /// When a host already runs for this state root (<see cref="RunningHost"/>), the path is handed to it instead: its login URL is
    /// printed (and opened unless <see cref="UiHostOptions.NoBrowser"/>) and this call returns at once.
    /// </summary>
    public static async Task RunAsync(UiHostOptions options, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Review is not null && LaunchTargets.ReviewPath(options.Review) is null)
        {
            throw new ArgumentException("--review needs the full local path of a plan file.", nameof(options));
        }

        if (await RunningHost.TryHandOffAsync(options, null, ct) is { } url)
        {
            Console.WriteLine(options.Json ? System.Text.Json.JsonSerializer.Serialize(new { url }) : url);
            if (!options.NoBrowser)
            {
                new BrowserLauncher().TryOpen(url);
            }

            return;
        }

        var app = AzCfgUiApp.Build(ToArgs(options));
        await app.RunAsync(ct);
    }

    /// <summary>The inverse of the configuration binding of <see cref="UiHostOptions"/>.</summary>
    public static string[] ToArgs(UiHostOptions options)
    {
        List<string> args = [$"--port={options.Port}", $"--no-browser={options.NoBrowser}", $"--json={options.Json}", $"--state-root={options.StateRoot}"];
        if (options.Demo is not null)
        {
            args.Add($"--demo={options.Demo}");
        }

        if (options.Open is not null)
        {
            args.Add($"--open={options.Open}");
            args.Add($"--open-default={options.OpenIsDefault}");
        }

        if (options.Review is not null)
        {
            args.Add($"--review={options.Review}");
        }

        return [.. args];
    }
}
