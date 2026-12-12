using System.ComponentModel;
using System.Diagnostics;

namespace AzCfg.Ui.Hosting;

/// <summary>
/// Opens the login URL: as an app window of Edge or Chrome when one is installed (<see cref="AppWindowBrowser"/>, 1.4.1), else in
/// the default browser. Virtual so tests can record instead of launching.
/// </summary>
public class BrowserLauncher
{
    /// <summary>Returns false when no browser could be started; the URL is already in the console either way.</summary>
    public virtual bool TryOpen(string url)
    {
        if (AppWindowBrowser.Find(AppWindowBrowser.Current, File.Exists, Environment.GetEnvironmentVariable) is { } app)
        {
            var info = new ProcessStartInfo(app) { UseShellExecute = false };
            foreach (var argument in AppWindowBrowser.Arguments(url))
            {
                info.ArgumentList.Add(argument);
            }

            if (TryStart(info))
            {
                return true;
            }
        }

        return TryStart(DefaultBrowser(url));
    }

    private static bool TryStart(ProcessStartInfo info)
    {
        try
        {
            using var process = Process.Start(info);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or PlatformNotSupportedException)
        {
            return false;
        }
    }

    private static ProcessStartInfo DefaultBrowser(string url) =>
        OperatingSystem.IsWindows() ? new ProcessStartInfo(url) { UseShellExecute = true }
        : OperatingSystem.IsMacOS() ? new ProcessStartInfo("open", url)
        : new ProcessStartInfo("xdg-open", url);
}
