using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Configuration;
using AzCfg.Ui.Application.State;

namespace AzCfg.Ui.Tests.Application.Configuration;

/// <summary>ADR 0019 D4: opening a view reads App Configuration once and each Key Vault reference once; a local edit reads nothing remote.</summary>
public sealed class ViewReadCountTests
{
    [Fact]
    public async Task OpeningTheActiveEnvironment_ReadsAppConfigurationOnceAndEachKeyVaultReferenceOnce()
    {
        using var world = new ConfigurationWorld();
        world.SeedRemoteSecret(ConfigurationWorld.Dev);
        world.SeedRemote(ConfigurationWorld.Dev, "crm:Db:Host", "h");
        await world.Sync.ReadRemoteConfigAsync(world.Binding, ConfigurationWorld.Dev, default);
        var perRead = world.ConfigStore.Reads;
        world.ConfigStore.Reset();

        var view = await world.Configuration.LoadAsync(world.Binding, ConfigurationWorld.Dev, default);

        Assert.Equal(perRead, world.ConfigStore.Reads);
        Assert.Equal(1, world.SecretStore.Gets);
        Assert.NotNull(view.Snapshot?.Summary);
        Assert.True(view.Snapshot.Summary.IsActive);
        Assert.Equal(["Api:Key", "Db:Host"], view.Rows.Select(r => r.Key));
    }

    [Fact]
    public async Task ALocalEdit_ReloadsTheViewWithoutAnyAppConfigurationRead()
    {
        using var world = new ConfigurationWorld();
        world.SeedRemoteSecret(ConfigurationWorld.Dev);
        world.SeedRemote(ConfigurationWorld.Dev, "crm:Db:Host", "h");
        await world.WriteValuesAsync(new LocalValue("Db:Host", "h"));
        var session = new ProjectSession("p");
        session.SetView(await world.Configuration.LoadAsync(world.Binding, ConfigurationWorld.Dev, default));
        world.ConfigStore.Reset();
        var secretReads = world.SecretStore.Gets;

        await world.LocalValues.SetPlainAsync(world.Binding, "Db:Host", "edited", default);
        session.Invalidate(InvalidationCause.LocalWrite);
        Assert.Null(session.View);
        var reloaded = await world.Configuration.LoadAsync(world.Binding, ConfigurationWorld.Dev, session.Remote, default);

        Assert.Equal(0, world.ConfigStore.Reads);
        // The in-memory vault stamps every secret with UpdatedOn, so the cached fingerprint is reused: no secret is read again.
        Assert.Equal(secretReads, world.SecretStore.Gets);
        Assert.Equal(DiffKind.Conflict, reloaded.Snapshot!.Diff!.Items.Single(i => i.Key == "Db:Host").Kind);
        Assert.Equal("edited", reloaded.Rows.Single(r => r.Key == "Db:Host").Local!.Value);
        Assert.Equal("h", reloaded.Rows.Single(r => r.Key == "Db:Host").Remote!.Value);
    }

    [Fact]
    public async Task ARemoteWrite_ReadsAppConfigurationAgain()
    {
        using var world = new ConfigurationWorld();
        world.SeedRemote(ConfigurationWorld.Dev, "crm:Db:Host", "h");
        var session = new ProjectSession("p");
        session.SetView(await world.Configuration.LoadAsync(world.Binding, ConfigurationWorld.Dev, default));
        world.ConfigStore.Reset();

        session.Invalidate(InvalidationCause.RemoteWrite);
        await world.Configuration.LoadAsync(world.Binding, ConfigurationWorld.Dev, session.Remote, default);

        Assert.True(world.ConfigStore.Reads > 0);
    }
}
