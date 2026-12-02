using AzCfg.Core.Layers;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Configuration;
using AzCfg.Ui.Application.Security;

namespace AzCfg.Ui.Tests.Application.Configuration;

public sealed class LayerLookupTests
{
    private static readonly ConfigLayers Layers = new(
        "Development",
        [new ConfigLayer(ConfigLayerKind.AppSettings, "appsettings.json", true), new ConfigLayer(ConfigLayerKind.UserSecrets, "secrets.json", true)],
        [
            new KeyLayers("A", [new KeyLayerValue(0, new StateValue.Plain("1"))], 0, null, AzureRelation.MissingInAzure),
            new KeyLayers("B", [new KeyLayerValue(1, new StateValue.Secret(null, "fp"))], 1, null, AzureRelation.MissingInAzure),
            new KeyLayers("C", [], null, new StateValue.Plain("3"), AzureRelation.MissingLocally),
        ]);

    [Fact]
    public void IndexOf_IgnoresCase_NullWhenNotLoaded()
    {
        Assert.Equal(0, LayerLookup.IndexOf(Layers, "APPSETTINGS.json"));
        Assert.Null(LayerLookup.IndexOf(Layers, "appsettings.Staging.json"));
    }

    [Fact]
    public void KeysIn_OnlyKeysTheFileSets()
    {
        Assert.Equal(["A"], LayerLookup.KeysIn(Layers, "appsettings.json"));
        Assert.Empty(LayerLookup.KeysIn(Layers, "missing.json"));
    }

    [Fact]
    public void ValueIn_AndDisplay_MaskSecrets()
    {
        Assert.Equal("1", LayerLookup.Display(LayerLookup.ValueIn(Layers, "A", 0)!));
        Assert.Null(LayerLookup.ValueIn(Layers, "A", 1));
        Assert.Equal(SecretPolicy.Mask, LayerLookup.Display(LayerLookup.ValueIn(Layers, "B", 1)!));
        Assert.Null(LayerLookup.Of(Layers, "Z"));
    }

    [Fact]
    public void LocalSources_AppSettingsTarget_IsNamedByItsFile()
    {
        Assert.Equal("appsettings.json", LocalSources.Of(LocalTargetKind.AppSettings));
        var development = new LocalTargetBinding(LocalTargetKind.AppSettings, "C:/p/p.csproj", LocalFileFormat.NestedJson, "appsettings.Development.json");
        Assert.Equal("appsettings.Development.json", LocalSources.Of(development));
        Assert.True(LocalSources.Matches(new LocalCell("v", false, development, ConfigScope.Service), "appsettings.development.json"));
    }
}
