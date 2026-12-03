using AzCfg.Infrastructure.InMemory;

namespace AzCfg.Infrastructure.Tests.InMemory;

public sealed class InMemoryAppSettingsStoreTests
{
    private const string App = "/subscriptions/sub/resourceGroups/rg/providers/Microsoft.Web/sites/api";

    private readonly InMemoryAppSettingsStore _store = new();

    [Fact]
    public async Task Read_UnknownApp_IsEmpty() =>
        Assert.Empty((await _store.ReadAsync(App, null, CancellationToken.None)).Settings);

    [Fact]
    public async Task Replace_ChangesETag_AndStaleETagFails()
    {
        _store.Seed(App, new Dictionary<string, string> { ["A"] = "1" });
        var first = await _store.ReadAsync(App, null, CancellationToken.None);

        var ok = await _store.ReplaceAsync(App, null, new Dictionary<string, string> { ["A"] = "2" }, first.ETag, CancellationToken.None);
        var second = await _store.ReadAsync(App, null, CancellationToken.None);
        var stale = await _store.ReplaceAsync(App, null, new Dictionary<string, string> { ["A"] = "3" }, first.ETag, CancellationToken.None);

        Assert.Equal(1, ok.Applied);
        Assert.NotEqual(first.ETag, second.ETag);
        Assert.Equal(0, stale.Applied);
        Assert.Equal(["A"], stale.Failed);
        Assert.Equal("2", (await _store.ReadAsync(App, null, CancellationToken.None)).Settings["A"]);
    }

    [Fact]
    public async Task Slots_AreSeparate()
    {
        _store.Seed(App, new Dictionary<string, string> { ["A"] = "prod" });
        _store.Seed(App, new Dictionary<string, string> { ["A"] = "stage" }, "stage");

        Assert.Equal("prod", (await _store.ReadAsync(App, null, CancellationToken.None)).Settings["A"]);
        Assert.Equal("stage", (await _store.ReadAsync(App, "stage", CancellationToken.None)).Settings["A"]);
    }

    [Fact]
    public async Task Discovery_AddApp_IsFoundWithHostEndpoint()
    {
        var world = new InMemoryWorld();
        var id = world.Discovery.AddApp("api", "api.azurewebsites.net");

        var apps = await world.Discovery.FindAppsAsync(CancellationToken.None);

        var app = Assert.Single(apps);
        Assert.Equal(id, app.Id);
        Assert.Equal(new Uri("https://api.azurewebsites.net"), app.Endpoint);
    }
}
