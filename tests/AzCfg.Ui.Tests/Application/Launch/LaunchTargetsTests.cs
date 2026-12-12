using AzCfg.Ui.Application.Launch;

namespace AzCfg.Ui.Tests.Application.Launch;

/// <summary>1.4.1: what <c>azcfg ui [PATH]</c> opens.</summary>
public sealed class LaunchTargetsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"azcfg-launch-{Guid.NewGuid():N}");

    public LaunchTargetsTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, true);

    private string Dir(params string[] parts)
    {
        var path = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(path);
        return path;
    }

    private static void Touch(string folder, string file) => File.WriteAllText(Path.Combine(folder, file), "<Project />");

    [Fact]
    public void ExplicitPath_IsAlwaysOpened()
    {
        var empty = Dir("empty");

        Assert.Equal(new LaunchRequest(empty), LaunchTargets.Resolve(empty, isDefault: false));
    }

    [Fact]
    public void ExplicitCsprojFile_OpensItsFolder()
    {
        var api = Dir("Api");
        Touch(api, "Api.csproj");

        Assert.Equal(new LaunchRequest(api), LaunchTargets.Resolve(Path.Combine(api, "Api.csproj"), isDefault: false));
    }

    [Theory]
    [InlineData("Shop.slnx")]
    [InlineData("Shop.sln")]
    [InlineData("Api.csproj")]
    [InlineData("azcfg.json")]
    public void DefaultPath_WithADotNetFile_IsOpened(string file)
    {
        var repo = Dir("repo");
        Touch(repo, file);

        Assert.Equal(new LaunchRequest(repo), LaunchTargets.Resolve(repo, isDefault: true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PathInsideAProject_OpensTheProjectFolder_FromThePath(bool isDefault)
    {
        var api = Dir("repo", "src", "Api");
        Touch(api, "Api.csproj");
        var controllers = Dir("repo", "src", "Api", "Controllers");

        Assert.Equal(new LaunchRequest(api, controllers), LaunchTargets.Resolve(controllers, isDefault));
    }

    [Fact]
    public void DefaultPath_OutsideAnyProject_ReopensTheLastWorkspace()
    {
        Assert.Equal(new LaunchRequest(null), LaunchTargets.Resolve(Dir("home", "docs"), isDefault: true));
    }

    [Fact]
    public void MissingExplicitPath_ReopensTheLastWorkspace()
    {
        Assert.Equal(new LaunchRequest(null), LaunchTargets.Resolve(Path.Combine(_root, "missing"), isDefault: false));
    }
}
