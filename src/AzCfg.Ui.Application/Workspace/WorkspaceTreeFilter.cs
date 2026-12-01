using AzCfg.Ui.Application.Layout;

namespace AzCfg.Ui.Application.Workspace;

/// <summary>
/// Applies the WORKSPACE explorer filter to a tree. The chips keep applications (<c>!IsLibrary</c>: not a class library or test
/// project), bound projects and projects shared via <c>azcfg.json</c>. The text (trimmed) is a case-insensitive substring of the
/// project or solution name: a matching project keeps its solution parent, a matching solution shows all its projects that pass the
/// chips. Solutions left without projects are dropped; an empty filter returns the tree itself.
/// </summary>
public static class WorkspaceTreeFilter
{
    public static WorkspaceTree Apply(WorkspaceTree tree, ExplorerFilter filter)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(filter);
        if (filter.IsEmpty)
        {
            return tree;
        }

        var text = filter.Text?.Trim() ?? string.Empty;
        var solutions = tree.Solutions
            .Select(s => s with
            {
                Projects = [.. s.Projects.Where(p => PassesChips(p, filter) && (Contains(s.Solution.Name, text) || Contains(p.Project.Project.Name, text)))],
            })
            .Where(s => s.Projects.Count > 0)
            .ToList();
        var loose = tree.LooseProjects.Where(p => PassesChips(p, filter) && Contains(p.Project.Project.Name, text)).ToList();
        return tree with { Solutions = solutions, LooseProjects = loose };
    }

    private static bool PassesChips(ProjectNode node, ExplorerFilter filter) =>
        (!filter.AppsOnly || !node.Project.Project.IsLibrary)
        && (!filter.BoundOnly || node.Binding is not null)
        && (!filter.SharedOnly || node.IsShared);

    private static bool Contains(string name, string text) =>
        text.Length == 0 || name.Contains(text, StringComparison.OrdinalIgnoreCase);
}
