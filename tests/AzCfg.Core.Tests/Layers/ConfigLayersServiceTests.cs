using AzCfg.Core.Health;
using AzCfg.Core.Layers;
using AzCfg.Core.Model;

namespace AzCfg.Core.Tests.Layers;

/// <summary>ADR 0017 D6 contract; layer reading arrives with S2b.</summary>
public class ConfigLayersServiceTests
{
    private static readonly ProjectBinding Binding = new(
        "repo",
        "orders",
        new(LocalTargetKind.AppSettingsLocal, "a.csproj", LocalFileFormat.NestedJson),
        new(LocalTargetKind.UserSecrets, "a.csproj", LocalFileFormat.NestedJson),
        new Dictionary<string, Uri>());

    [Fact]
    public async Task GetAsync_EchoesRuntimeEnvironment()
    {
        var layers = await new ConfigLayersService().GetAsync(Binding, "Staging", CancellationToken.None);

        Assert.Equal("Staging", layers.RuntimeEnvironment);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public async Task GetAsync_BlankRuntimeEnvironment_Throws(string runtime)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => new ConfigLayersService().GetAsync(Binding, runtime, CancellationToken.None));
    }

    [Fact]
    public void HealthSeverity_InfoSortsBelowWarning()
    {
        Assert.True(HealthSeverity.Info < HealthSeverity.Warning);
        Assert.True(HealthSeverity.Warning < HealthSeverity.Error);
    }
}
