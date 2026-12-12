namespace AzCfg.Ui.Hosting;

/// <summary>
/// Finds an installed Edge or Chrome (in that order, then Chromium) to open the UI as an app window (<c>--app=&lt;url&gt;</c>,
/// 1.4.1). <c>null</c> when none is installed: the caller then opens the default browser.
/// </summary>
public static class AppWindowBrowser
{
    public enum Platform
    {
        Windows,
        MacOs,
        Linux,
    }

    public static Platform Current => OperatingSystem.IsWindows() ? Platform.Windows : OperatingSystem.IsMacOS() ? Platform.MacOs : Platform.Linux;

    public static string? Find(Platform platform, Func<string, bool> exists, Func<string, string?> environment) =>
        Candidates(platform, environment).FirstOrDefault(exists);

    public static IReadOnlyList<string> Arguments(string url) => [$"--app={url}"];

    private static IEnumerable<string> Candidates(Platform platform, Func<string, string?> environment)
    {
        switch (platform)
        {
            case Platform.Windows:
                string[] roots = [.. new[] { "ProgramFiles(x86)", "ProgramFiles", "LOCALAPPDATA" }.Select(environment).OfType<string>()];
                foreach (var relative in new[] { @"Microsoft\Edge\Application\msedge.exe", @"Google\Chrome\Application\chrome.exe" })
                {
                    foreach (var root in roots)
                    {
                        yield return $@"{root.TrimEnd('\\')}\{relative}";
                    }
                }

                break;
            case Platform.MacOs:
                yield return "/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge";
                yield return "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome";
                yield return "/Applications/Chromium.app/Contents/MacOS/Chromium";
                break;
            default:
                var dirs = (environment("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
                foreach (var name in new[] { "microsoft-edge", "microsoft-edge-stable", "google-chrome", "google-chrome-stable", "chromium", "chromium-browser" })
                {
                    foreach (var dir in dirs)
                    {
                        yield return Path.Combine(dir, name);
                    }
                }

                break;
        }
    }
}
