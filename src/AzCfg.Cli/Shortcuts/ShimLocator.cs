namespace AzCfg.Cli.Shortcuts;

/// <summary>
/// Finds the executable a shortcut should start: the installed tool shim (<c>&lt;tools&gt;/azcfg[.exe]</c>), else one on <c>PATH</c>.
/// A path inside a <c>.store</c> folder is never returned: it is versioned and disappears on update (so <c>dotnet run</c> output is no target).
/// </summary>
public sealed class ShimLocator(string toolsFolder, string? pathVariable, bool windows, Func<string, bool> fileExists)
{
    public static ShimLocator Current() => new(
        Path.Combine(Environment.GetEnvironmentVariable("DOTNET_CLI_HOME") is { Length: > 0 } cli ? cli : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet", "tools"),
        Environment.GetEnvironmentVariable("PATH"),
        OperatingSystem.IsWindows(),
        File.Exists);

    public string? Find()
    {
        var name = windows ? "azcfg.exe" : "azcfg";
        var shim = Path.Combine(toolsFolder, name);
        if (fileExists(shim))
        {
            return shim;
        }

        foreach (var raw in (pathVariable ?? "").Split(Path.PathSeparator))
        {
            var folder = raw.Trim().Trim('"');
            if (folder.Length == 0 || !Path.IsPathRooted(folder))
            {
                continue;
            }

            var candidate = Path.Combine(folder, name);
            if (!InStore(candidate) && fileExists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static bool InStore(string path) =>
        path.Split('/', '\\').Any(s => string.Equals(s, ".store", StringComparison.OrdinalIgnoreCase));
}
