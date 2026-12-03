using AzCfg.Core.Model;
using AzCfg.Core.Remotes;

namespace AzCfg.Core.Tests.Remotes;

public sealed class RemoteResolverTests
{
    private const string AppId = "/subscriptions/s1/resourceGroups/rg/providers/Microsoft.Web/sites/orders-func";
    private static readonly ConfigEnvironment Dev = new("dev", new Uri("https://store.azconfig.io"), null, false);

    private static ProjectBinding Binding(params RemoteBinding[] remotes) => new(
        "C:/repo", "orders",
        new LocalTargetBinding(LocalTargetKind.LocalSettings, "C:/repo/Orders", LocalFileFormat.FlatDictionary),
        new LocalTargetBinding(LocalTargetKind.LocalSettings, "C:/repo/Orders", LocalFileFormat.FlatDictionary),
        new Dictionary<string, Uri>(),
        Remotes: remotes);

    [Fact]
    public void ParseLocation_reads_a_web_site_resource_id()
    {
        var location = RemoteResolver.ParseLocation(AppId);

        Assert.Equal(new RemoteLocation(RemoteKind.AppServiceSettings, AppId), location);
    }

    [Fact]
    public void ParseLocation_reads_the_slot_after_at()
    {
        var location = RemoteResolver.ParseLocation(AppId + "@staging");

        Assert.Equal(new RemoteLocation(RemoteKind.AppServiceSettings, AppId, Slot: "staging"), location);
    }

    [Theory]
    [InlineData("")]
    [InlineData("orders-func")]
    [InlineData("/subscriptions/s1/resourceGroups/rg/providers/Microsoft.KeyVault/vaults/kv")]
    [InlineData("/subscriptions/s1/resourceGroups/rg/providers/Microsoft.Web/sites/app@")]
    public void ParseLocation_rejects_anything_but_a_site_id(string value)
    {
        Assert.Throws<ArgumentException>(() => RemoteResolver.ParseLocation(value));
    }

    [Fact]
    public void SplitSide_separates_env_and_remote()
    {
        Assert.Equal(("dev", "app"), RemoteResolver.SplitSide("dev@app"));
        Assert.Equal(("dev", (string?)null), RemoteResolver.SplitSide("dev"));
    }

    [Fact]
    public void Resolve_without_remote_returns_the_environment_unchanged()
    {
        Assert.Same(Dev, RemoteResolver.Resolve(Dev, Binding(), null));
        Assert.Same(Dev, RemoteResolver.Resolve(Dev, Binding(), "appconfig"));
    }

    [Fact]
    public void Resolve_attaches_the_bound_remote_location_and_keep_patterns()
    {
        var location = new RemoteLocation(RemoteKind.AppServiceSettings, AppId);
        var binding = Binding(new RemoteBinding("app", RemoteKind.AppServiceSettings, new Dictionary<string, RemoteLocation> { ["DEV"] = location }, ["Trigger*"]));

        var env = RemoteResolver.Resolve(Dev, binding, "APP");

        Assert.Equal(new BoundRemote("app", location, ["Trigger*"]).Name, env.Remote!.Name);
        Assert.Equal(location, env.Remote.Location);
        Assert.Equal(["Trigger*"], env.Remote.Keep);
        Assert.Equal("dev@app", env.DisplayName);
    }

    [Fact]
    public void Resolve_unknown_remote_or_missing_environment_throws_with_a_fix()
    {
        var binding = Binding(new RemoteBinding("app", RemoteKind.AppServiceSettings, new Dictionary<string, RemoteLocation>()));

        var unknown = Assert.Throws<InvalidOperationException>(() => RemoteResolver.Resolve(Dev, binding, "other"));
        var missing = Assert.Throws<InvalidOperationException>(() => RemoteResolver.Resolve(Dev, binding, "app"));

        Assert.Contains("azcfg config set project.remote.other.dev", unknown.Message);
        Assert.Contains("azcfg config set project.remote.app.dev", missing.Message);
    }

    [Theory]
    [InlineData("app", true)]
    [InlineData("orders-func2", true)]
    [InlineData("appconfig", false)]
    [InlineData("App", false)]
    [InlineData("a.b", false)]
    [InlineData("", false)]
    public void IsValidName_allows_lowercase_letters_digits_and_dashes(string name, bool valid)
    {
        Assert.Equal(valid, RemoteResolver.IsValidName(name));
    }
}
