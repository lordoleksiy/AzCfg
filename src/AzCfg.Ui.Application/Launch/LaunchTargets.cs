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

    /// <summary>
    /// As <see cref="Resolve(string, bool)"/> for <c>azcfg ui [PATH] --review FILE</c>: <paramref name="path"/> may be <c>null</c> (only a
    /// plan file is opened), <see cref="LaunchRequest.Review"/> is <see cref="ReviewPath"/> of <paramref name="review"/>.
    /// </summary>
    public static LaunchRequest Resolve(string? path, bool isDefault, string? review) =>
        (path is null ? new LaunchRequest(null) : Resolve(path, isDefault)) with { Review = ReviewPath(review) };

    /// <summary>
    /// The plan file path of <c>--review</c>, or <c>null</c> when it is none. Only a full local path is accepted: no relative path (the
    /// host's working directory is not the caller's), no network share (<c>\\server\share</c>) and no device path (<c>\\?\</c>).
    /// The file itself is untrusted input and is read later.
    /// </summary>
    public static string? ReviewPath(string? file)
    {
        if (string.IsNullOrWhiteSpace(file) || file.Contains('\0') || !Path.IsPathFullyQualified(file)
            || file.StartsWith(@"\\", StringComparison.Ordinal) || file.StartsWith("//", StringComparison.Ordinal))
        {
            return null;
        }

        return Path.GetFullPath(file);
    }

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
