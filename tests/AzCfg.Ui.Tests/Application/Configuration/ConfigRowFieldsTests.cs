using AzCfg.Core.Model;
using AzCfg.Ui.Application.Configuration;

namespace AzCfg.Ui.Tests.Application.Configuration;

/// <summary>ADR 0020 D1: the key-model fields <c>ConfigurationService</c> adds to a row.</summary>
public sealed class ConfigRowFieldsTests
{
    private static string PathOf(ConfigurationWorld world, string name) => Path.Combine(Path.GetDirectoryName(world.CsprojPath)!, name);

    private static ConfigRow Row(ConfigurationView view, string key) => view.Rows.Single(r => r.Key == key);

    [Fact]
    public async Task LoadAsync_SameKeyInTwoFilesOfTheLayer_HasCopies()
    {
        using var world = new ConfigurationWorld();
        File.WriteAllText(PathOf(world, "appsettings.json"), "{ \"Db\": { \"Host\": \"a\" } }");
        File.WriteAllText(PathOf(world, "appsettings.local.json"), "{ \"Db\": { \"Host\": \"b\" }, \"Only\": \"x\" }");

        var view = await world.Configuration.LoadAsync(world.Binding, ConfigurationWorld.Dev, default);

        Assert.Equal(2, Row(view, "Db:Host").Copies!.Copies.Count);
        Assert.Null(Row(view, "Only").Copies);
        Assert.All(view.Rows, r => Assert.False(r.HasProblem));
    }

    [Fact]
    public async Task LoadAsync_KeyOfALaterRuntimeLayer_IsOverriddenByThatFile()
    {
        using var world = new ConfigurationWorld(valuesKind: LocalTargetKind.AppSettings);
        File.WriteAllText(PathOf(world, "appsettings.json"), "{ \"Db\": { \"Host\": \"a\" }, \"Plain\": \"p\" }");
        File.WriteAllText(PathOf(world, "appsettings.Development.json"), "{ \"Db\": { \"Host\": \"dev\" } }");

        var view = await world.Configuration.LoadAsync(world.Binding, ConfigurationWorld.Dev, default);

        Assert.Equal("appsettings.Development.json", Row(view, "Db:Host").OverriddenBy);
        Assert.Null(Row(view, "Plain").OverriddenBy);
    }

    [Fact]
    public async Task LoadAsync_UnmanagedKeyOfATrackedFile_IsUnmanaged()
    {
        using var world = new ConfigurationWorld(valuesKind: LocalTargetKind.AppSettings);
        world.SeedRemote(ConfigurationWorld.Dev, "crm:Db:Host", "h");
        await world.PullAsync(ConfigurationWorld.Dev);
        File.WriteAllText(PathOf(world, "appsettings.json"), "{ \"Db\": { \"Host\": \"h\" }, \"Logging\": { \"Level\": \"Info\" } }");

        var view = await world.Configuration.LoadAsync(world.Binding, ConfigurationWorld.Dev, default);

        Assert.True(Row(view, "Logging:Level").IsUnmanaged);
        Assert.False(Row(view, "Db:Host").IsUnmanaged);
    }

    [Fact]
    public async Task LoadAsync_KeysDifferingOnlyInCase_NameEachOther()
    {
        using var world = new ConfigurationWorld();
        world.SeedRemote(ConfigurationWorld.Dev, "crm:Db:Host", "h");
        File.WriteAllText(PathOf(world, "appsettings.local.json"), "{ \"db\": { \"host\": \"x\" }, \"Other\": \"o\" }");

        var view = await world.Configuration.LoadAsync(world.Binding, ConfigurationWorld.Dev, default);

        Assert.Equal("db:host", Row(view, "Db:Host").CaseMismatch);
        Assert.Equal("Db:Host", Row(view, "db:host").CaseMismatch);
        Assert.Null(Row(view, "Other").CaseMismatch);
    }
}
