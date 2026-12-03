using AzCfg.Core.Remotes;
using AzCfg.Ui.Application.Remotes;

namespace AzCfg.Ui.Tests.Application.Remotes;

public sealed class RemoteServiceTests
{
    [Fact]
    public void Options_AppConfigurationFirstThenBoundRemotes()
    {
        var w = new RemoteWorld();

        var options = w.Remotes.Options(w.Orders, "dev");

        Assert.Equal(
            [new RemoteOption(null, "App Configuration", null, true), new RemoteOption("func", "App settings of orders-func-dev", "orders-func-dev", true)],
            options);
    }

    [Fact]
    public void Options_RemoteWithoutLocationForEnvironment_IsNotBound()
    {
        var w = new RemoteWorld();

        var option = w.Remotes.Options(w.Orders, "prod")[1];

        Assert.Equal(new RemoteOption("func", "App settings of func", null, false), option);
    }

    [Fact]
    public void Options_Slot_ShowsAppAndSlot()
    {
        var w = new RemoteWorld();
        var binding = w.Orders with
        {
            Remotes = [new RemoteBinding("web", RemoteKind.AppServiceSettings, new Dictionary<string, RemoteLocation> { ["dev"] = RemoteResolver.ParseLocation(w.OrdersApp + "@staging") })],
        };

        Assert.Equal("App settings of orders-func-dev/staging", w.Remotes.Options(binding, "dev")[1].DisplayName);
    }

    [Fact]
    public void Resolve_NullRemote_ReturnsEnvironmentUnchanged_NamedRemote_SetsRemote()
    {
        var w = new RemoteWorld();

        Assert.Same(w.Env, w.Remotes.Resolve(w.Orders, w.Env, null));
        Assert.Equal("dev@func", w.Remotes.Resolve(w.Orders, w.Env, "func").DisplayName);
    }

    [Fact]
    public async Task ListAppsAsync_OrderedByName()
    {
        var w = new RemoteWorld();

        var apps = await w.Remotes.ListAppsAsync(w.Ct);

        Assert.Equal(["billing-func-dev", "orders-func-dev"], apps.Select(a => a.Name));
    }

    [Fact]
    public async Task SetLocationAsync_AddsRemoteAndReturnsSavedBinding()
    {
        var w = new RemoteWorld();

        var binding = await w.Remotes.SetLocationAsync(w.Orders, "web", "dev", w.BillingApp, w.Ct);

        var web = Assert.Single(binding.Remotes!, r => r.Name == "web");
        Assert.Equal(w.BillingApp, web.LocationByEnvironment["dev"].Address);
        var saved = await w.World.State.LoadBindingAsync(w.Orders.RepoPath, w.Ct);
        Assert.Equal(["func", "web"], saved!.Remotes!.Select(r => r.Name).Order());
    }

    [Fact]
    public async Task SetLocationAsync_NullLocation_RemovesRemote()
    {
        var w = new RemoteWorld();

        var binding = await w.Remotes.SetLocationAsync(w.Orders, "func", "dev", null, w.Ct);

        Assert.Null(binding.Remotes);
    }

    [Fact]
    public async Task AddKeepAsync_AppendsPatternOnce()
    {
        var w = new RemoteWorld();

        await w.Remotes.AddKeepAsync(w.Orders, "func", "ServiceBus:*", w.Ct);
        var binding = await w.Remotes.AddKeepAsync(w.Orders, "func", "ServiceBus:*", w.Ct);
        binding = await w.Remotes.AddKeepAsync(binding, "func", "Storage", w.Ct);

        Assert.Equal(["ServiceBus:*", "Storage"], Assert.Single(binding.Remotes!).Keep);
    }
}
