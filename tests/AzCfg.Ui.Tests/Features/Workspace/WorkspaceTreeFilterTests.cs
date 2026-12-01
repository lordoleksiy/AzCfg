using AzCfg.Ui.Application.Layout;
using AzCfg.Ui.Application.Workspace;
using static AzCfg.Ui.Tests.Features.Workspace.ShellFixtures;

namespace AzCfg.Ui.Tests.Features.Workspace;

public sealed class WorkspaceTreeFilterTests
{
    private static WorkspaceTree Sample() => Tree(
        [
            Solution("Shop", Node("Orders.Api", Binding("Orders.Api")), Node("Billing"), Node("Shop.Contracts", null, true)),
            Solution("Blog", Node("Blog.Web", Binding("Blog.Web")), Node("Blog.Tests", null, true)),
        ],
        Node("Tools"));

    private static List<string> Names(WorkspaceTree tree) =>
        [.. tree.Solutions.SelectMany(s => s.Projects.Select(p => $"{s.Solution.Name}/{p.Project.Project.Name}")), .. tree.LooseProjects.Select(p => p.Project.Project.Name)];

    [Fact]
    public void Apply_EmptyFilter_ReturnsTheSameTree()
    {
        var tree = Sample();

        Assert.Same(tree, WorkspaceTreeFilter.Apply(tree, ExplorerFilter.None));
    }

    [Fact]
    public void Apply_Text_IsCaseInsensitiveSubstringAndKeepsTheSolutionParent()
    {
        var result = WorkspaceTreeFilter.Apply(Sample(), new ExplorerFilter("ORDERS"));

        Assert.Equal(["Shop/Orders.Api"], Names(result));
        Assert.Equal(["Shop"], result.Solutions.Select(s => s.Solution.Name));
    }

    [Fact]
    public void Apply_TextMatchingSolutionName_ShowsAllItsProjects()
    {
        var result = WorkspaceTreeFilter.Apply(Sample(), new ExplorerFilter("blog"));

        Assert.Equal(["Blog/Blog.Web", "Blog/Blog.Tests"], Names(result));
    }

    [Fact]
    public void Apply_Text_MatchesLooseProjects()
    {
        Assert.Equal(["Tools"], Names(WorkspaceTreeFilter.Apply(Sample(), new ExplorerFilter(" tool "))));
    }

    [Fact]
    public void Apply_AppsOnly_HidesLibrariesAndTests()
    {
        var result = WorkspaceTreeFilter.Apply(Sample(), new ExplorerFilter(AppsOnly: true));

        Assert.Equal(["Shop/Orders.Api", "Shop/Billing", "Blog/Blog.Web", "Tools"], Names(result));
    }

    [Fact]
    public void Apply_BoundOnly_KeepsBoundProjects()
    {
        var result = WorkspaceTreeFilter.Apply(Sample(), new ExplorerFilter(BoundOnly: true));

        Assert.Equal(["Shop/Orders.Api", "Blog/Blog.Web"], Names(result));
    }

    [Fact]
    public void Apply_SharedOnly_KeepsProjectsWithAManifest()
    {
        var shared = Node("Orders.Api", Binding("Orders.Api")) with { ManifestPath = $"{Root}/azcfg.json" };
        var tree = Tree([Solution("Shop", shared, Node("Billing"))], Node("Tools"));

        var result = WorkspaceTreeFilter.Apply(tree, new ExplorerFilter(SharedOnly: true));

        Assert.Equal(["Shop/Orders.Api"], Names(result));
    }

    [Fact]
    public void Apply_SolutionNameMatchAndChip_CombineAndDropEmptySolutions()
    {
        var result = WorkspaceTreeFilter.Apply(Sample(), new ExplorerFilter("shop", BoundOnly: true));

        Assert.Equal(["Shop/Orders.Api"], Names(result));
        Assert.Equal(["Shop"], result.Solutions.Select(s => s.Solution.Name));
    }

    [Fact]
    public void Apply_NoMatch_ReturnsEmptyTreeWithTheSameRoot()
    {
        var result = WorkspaceTreeFilter.Apply(Sample(), new ExplorerFilter("zzz"));

        Assert.Empty(result.Solutions);
        Assert.Empty(result.LooseProjects);
        Assert.Equal(Root, result.RootPath);
    }
}
