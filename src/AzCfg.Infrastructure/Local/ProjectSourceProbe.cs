using System.Xml;
using System.Xml.Linq;
using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;

namespace AzCfg.Infrastructure.Local;

/// <summary>
/// <see cref="IProjectSourceProbe"/>: a case-insensitive text search of the <c>*.cs</c> files of the project and of every project it
/// references through <c>ProjectReference</c> (transitively; e.g. a ServiceDefaults project that adds the file), skipping <c>bin</c>,
/// <c>obj</c>, <c>node_modules</c> and dot-folders like <see cref="CsprojDetector"/>. Conservative, so a false "not loaded" warning is
/// rare: the file name or its stem without <c>.json</c> (a name built at runtime, <c>$"appsettings.local.{ext}"</c>) counts.
/// Returns only whether a file mentions the name; contents never leave this class. A missing project folder has no references.
/// </summary>
public sealed class ProjectSourceProbe : IProjectSourceProbe
{
    private const string Json = ".json";

    public async Task<bool> ReferencesFileAsync(ProjectInfo project, string fileName, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

        var stem = fileName.EndsWith(Json, StringComparison.OrdinalIgnoreCase) && fileName.Length > Json.Length ? fileName[..^Json.Length] : fileName;
        var csproj = Path.GetFullPath(Path.IsPathRooted(project.CsprojPath) ? project.CsprojPath : Path.Combine(project.RepoPath, project.CsprojPath));

        foreach (var folder in ProjectFolders(csproj))
        {
            foreach (var file in SourceFiles(folder))
            {
                ct.ThrowIfCancellationRequested();
                var text = await File.ReadAllTextAsync(file, ct);
                if (text.Contains(stem, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Distinct existing folders of the project and its transitive project references (cycles and missing projects skipped).</summary>
    private static IEnumerable<string> ProjectFolders(string csproj)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        HashSet<string> seen = new(comparer);
        HashSet<string> folders = new(comparer);
        Queue<string> pending = new([csproj]);
        while (pending.TryDequeue(out var current))
        {
            if (!seen.Add(current) || Path.GetDirectoryName(current) is not { } folder || !Directory.Exists(folder))
            {
                continue;
            }

            if (folders.Add(folder))
            {
                yield return folder;
            }

            foreach (var reference in References(current))
            {
                pending.Enqueue(Path.GetFullPath(Path.Combine(folder, reference)));
            }
        }
    }

    /// <summary><c>ProjectReference</c> includes of a project file; none when it is missing or not XML.</summary>
    private static IEnumerable<string> References(string csproj)
    {
        if (!File.Exists(csproj))
        {
            return [];
        }

        try
        {
            return [.. XDocument.Load(csproj).Descendants()
                .Where(e => e.Name.LocalName == "ProjectReference")
                .Select(e => ((string?)e.Attribute("Include"))?.Trim())
                .Where(i => !string.IsNullOrEmpty(i))
                .Select(i => i!.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar))];
        }
        catch (XmlException)
        {
            return [];
        }
    }

    private static IEnumerable<string> SourceFiles(string root)
    {
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var dir = pending.Pop();
            foreach (var file in Directory.EnumerateFiles(dir, "*.cs").Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)))
            {
                yield return file;
            }

            foreach (var sub in Directory.EnumerateDirectories(dir).Where(d => !CsprojDetector.IsSkippedDirectory(Path.GetFileName(d))))
            {
                pending.Push(sub);
            }
        }
    }
}
