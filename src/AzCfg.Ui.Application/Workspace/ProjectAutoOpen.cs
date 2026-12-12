namespace AzCfg.Ui.Application.Workspace;

/// <summary>
/// Which project to show after a folder is opened (1.4.1): the application project whose folder holds the launch path (the
/// deepest one), else the last project selected in this folder (<see cref="WorkspaceEntry.LastProject"/>, if still in the tree),
/// else the folder's only application project; <c>null</c> otherwise. Libraries are never chosen.
/// </summary>
public sealed class ProjectAutoOpen(IWorkspaceRegistry registry)
{
    public async Task<ProjectNode?> ChooseAsync(WorkspaceTree tree, string? launchPath, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tree);
        var apps = tree.Solutions.SelectMany(s => s.Projects).Concat(tree.LooseProjects)
            .Where(n => !n.Project.Project.IsLibrary)
            .DistinctBy(n => n.Id, PathKeys.Comparer)
            .ToList();

        if (launchPath is not null
            && apps.Where(n => Contains(Folder(n), launchPath)).MaxBy(n => Folder(n).Length) is { } launched)
        {
            return launched;
        }

        var entry = (await registry.ListAsync(ct)).FirstOrDefault(e => PathKeys.Same(e.RootPath, tree.RootPath));
        if (entry?.LastProject is { } last && apps.FirstOrDefault(n => PathKeys.Same(n.Id, last)) is { } remembered)
        {
            return remembered;
        }

        return apps is [var only] ? only : null;
    }

    /// <summary>Remembers <paramref name="projectId"/> as the last project selected in the open folder.</summary>
    public Task RememberAsync(WorkspaceTree tree, string projectId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tree);
        return registry.SetLastProjectAsync(tree.RootPath, projectId, ct);
    }

    private static string Folder(ProjectNode node) => Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(PathKeys.Full(node.Id))!);

    private static bool Contains(string folder, string path)
    {
        var full = Path.TrimEndingDirectorySeparator(PathKeys.Full(path));
        return PathKeys.Comparer.Equals(full, folder) || full.StartsWith(folder + Path.DirectorySeparatorChar, PathKeys.Comparison);
    }
}
