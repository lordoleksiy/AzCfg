namespace AzCfg.Ui.Application.Launch;

/// <summary>
/// The <see cref="LaunchRequest"/> of <c>azcfg ui [PATH]</c> (ADR 0016 amendment). A file (a <c>.csproj</c> or a solution) stands for its
/// folder. A folder inside a project (it holds none of the markers below, an ancestor holds a <c>.csproj</c>) opens that project's
/// folder, remembering the path to pick the project. Otherwise an explicit folder is opened as it is, and the default path (the current
/// directory) only when it holds a <c>.sln</c>, <c>.slnx</c>, <c>.csproj</c> or <c>azcfg.json</c>; else, or when the path does not exist,
/// the last workspace is reopened.
/// </summary>
public static class LaunchTargets
{
    private static readonly string[] Markers = ["*.sln", "*.slnx", "*.csproj", "azcfg.json"];

    public static LaunchRequest Resolve(string path, bool isDefault)
    {
        var full = Path.GetFullPath(path);
        var folder = Directory.Exists(full) ? full : File.Exists(full) ? Path.GetDirectoryName(full) : null;
        if (folder is null)
        {
            return new LaunchRequest(null);
        }

        folder = Path.TrimEndingDirectorySeparator(folder);
        if (Markers.Any(m => Has(folder, m)))
        {
            return new LaunchRequest(folder);
        }

        for (var dir = Path.GetDirectoryName(folder); dir is not null; dir = Path.GetDirectoryName(dir))
        {
            if (Has(dir, "*.csproj"))
            {
                return new LaunchRequest(Path.TrimEndingDirectorySeparator(dir), folder);
            }
        }

        return isDefault ? new LaunchRequest(null) : new LaunchRequest(folder);
    }

    private static bool Has(string folder, string pattern)
    {
        try
        {
            return Directory.EnumerateFiles(folder, pattern, SearchOption.TopDirectoryOnly).Any();
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }
}
