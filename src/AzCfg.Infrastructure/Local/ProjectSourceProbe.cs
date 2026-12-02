using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;

namespace AzCfg.Infrastructure.Local;

/// <summary>
/// <see cref="IProjectSourceProbe"/>: a case-insensitive text search of the project's <c>*.cs</c> files (its folder and subfolders,
/// skipping <c>bin</c>, <c>obj</c>, <c>node_modules</c> and dot-folders like <see cref="CsprojDetector"/>). Returns only whether a
/// file mentions the name; contents never leave this class. A missing project folder has no references.
/// </summary>
public sealed class ProjectSourceProbe : IProjectSourceProbe
{
    public async Task<bool> ReferencesFileAsync(ProjectInfo project, string fileName, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

        var csproj = Path.IsPathRooted(project.CsprojPath) ? project.CsprojPath : Path.Combine(project.RepoPath, project.CsprojPath);
        var folder = Path.GetDirectoryName(Path.GetFullPath(csproj));
        if (folder is null || !Directory.Exists(folder))
        {
            return false;
        }

        foreach (var file in SourceFiles(folder))
        {
            ct.ThrowIfCancellationRequested();
            var text = await File.ReadAllTextAsync(file, ct);
            if (text.Contains(fileName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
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
