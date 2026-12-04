using AzCfg.Core.Layers;
using AzCfg.Ui.Application.State;

namespace AzCfg.Ui.Tests.State;

/// <summary>ADR 0017 D6 UI contract: runtime environment, cached layers, layer file filter.</summary>
public sealed class ProjectSessionLayersTests
{
    private static ConfigLayers Layers(string runtime = "Development") => new(runtime, [new(ConfigLayerKind.AppSettings, "appsettings.json", false)], []);

    [Fact]
    public void Defaults_DevelopmentNoLayersNoLayerFilter()
    {
        var session = new ProjectSession("p");

        Assert.Equal("Development", session.RuntimeEnvironment);
        Assert.Null(session.Layers);
        Assert.Null(session.LayerFilter);
    }

    [Fact]
    public void SetRuntimeEnvironment_Different_ClearsLayers()
    {
        var session = new ProjectSession("p");
        session.SetLayers(Layers());
        var changed = 0;
        session.Changed += () => changed++;

        session.SetRuntimeEnvironment("Staging");

        Assert.Equal("Staging", session.RuntimeEnvironment);
        Assert.Null(session.Layers);
        Assert.Equal(1, changed);
    }

    [Fact]
    public void LayersVersion_BumpsWhenLayersAreDropped_NotOnSetOrSameRuntime()
    {
        var session = new ProjectSession("p");
        var start = session.LayersVersion;

        session.SetLayers(Layers());
        session.SetRuntimeEnvironment("development");
        Assert.Equal(start, session.LayersVersion);

        session.SetRuntimeEnvironment("Staging");
        Assert.Equal(start + 1, session.LayersVersion);

        session.Invalidate(InvalidationCause.Refresh);
        Assert.Equal(start + 2, session.LayersVersion);
    }

    [Fact]
    public void SetRuntimeEnvironment_SameOtherCase_KeepsLayers()
    {
        var session = new ProjectSession("p");
        session.SetLayers(Layers());

        session.SetRuntimeEnvironment("development");

        Assert.NotNull(session.Layers);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void SetRuntimeEnvironment_Blank_Throws(string name)
    {
        Assert.ThrowsAny<ArgumentException>(() => new ProjectSession("p").SetRuntimeEnvironment(name));
    }

    [Fact]
    public void Invalidate_ClearsLayers()
    {
        var session = new ProjectSession("p");
        session.SetLayers(Layers());

        session.Invalidate(InvalidationCause.Refresh);

        Assert.Null(session.Layers);
    }

    [Fact]
    public void LayerFilterAndSourceFilter_AreMutuallyExclusive()
    {
        var session = new ProjectSession("p");
        session.SetSourceFilter("appsettings.local.json");

        session.SetLayerFilter("appsettings.Production.json");
        Assert.Equal("appsettings.Production.json", session.LayerFilter);
        Assert.Null(session.SourceFilter);

        session.SetSourceFilter("user-secrets");
        Assert.Null(session.LayerFilter);
        Assert.Equal("user-secrets", session.SourceFilter);
    }
}
