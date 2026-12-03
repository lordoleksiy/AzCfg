using AzCfg.Core.Model;
using AzCfg.Core.Remotes;
using AzCfg.Infrastructure.State;

namespace AzCfg.Infrastructure.Tests.State;

public sealed class JsonUserStateStoreRemotesTests : IDisposable
{
    private const string Repo = "C:\\repos\\svc";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "azcfg-tests-" + Guid.NewGuid().ToString("N"));
    private readonly JsonUserStateStore _store;

    public JsonUserStateStoreRemotesTests() => _store = new JsonUserStateStore(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static ProjectBinding Binding(IReadOnlyList<RemoteBinding>? remotes) => new(
        Repo,
        "orders",
        new LocalTargetBinding(LocalTargetKind.AppSettingsLocal, "C:\\repos\\svc\\Api\\Api.csproj", LocalFileFormat.NestedJson),
        new LocalTargetBinding(LocalTargetKind.LocalSettings, "C:\\repos\\svc\\Fn\\Fn.csproj", LocalFileFormat.FlatDictionary),
        new Dictionary<string, Uri> { ["dev"] = new("https://kv-dev.vault.azure.net/") },
        "dev",
        Remotes: remotes);

    [Fact]
    public async Task Remotes_RoundTrip_WithSlotLabelAndKeep()
    {
        var remotes = new List<RemoteBinding>
        {
            new(
                "app",
                RemoteKind.AppServiceSettings,
                new Dictionary<string, RemoteLocation>
                {
                    ["dev"] = new(RemoteKind.AppServiceSettings, "/subscriptions/s/resourceGroups/rg/providers/Microsoft.Web/sites/api", null, "stage"),
                    ["prod"] = new(RemoteKind.AppServiceSettings, "/subscriptions/s/resourceGroups/rg/providers/Microsoft.Web/sites/api-prod"),
                },
                ["WEBSITE_*", "Custom:*"]),
            new(
                "cfg",
                RemoteKind.AppConfiguration,
                new Dictionary<string, RemoteLocation> { ["dev"] = new(RemoteKind.AppConfiguration, "https://cfg.azconfig.io", "dev") }),
        };

        await _store.SaveBindingAsync(Binding(remotes), CancellationToken.None);
        var loaded = (await _store.LoadBindingAsync(Repo, CancellationToken.None))!.Remotes!;

        Assert.Equal(2, loaded.Count);
        Assert.Equal(RemoteKind.AppServiceSettings, loaded[0].Kind);
        Assert.Equal(["WEBSITE_*", "Custom:*"], loaded[0].Keep);
        Assert.Equal(remotes[0].LocationByEnvironment["dev"], loaded[0].LocationByEnvironment["dev"]);
        Assert.Equal(remotes[0].LocationByEnvironment["prod"], loaded[0].LocationByEnvironment["prod"]);
        Assert.Null(loaded[1].Keep);
        Assert.Equal(remotes[1].LocationByEnvironment["dev"], loaded[1].LocationByEnvironment["dev"]);
    }

    [Fact]
    public async Task ProjectsJson_WithoutRemotes_StillLoads()
    {
        // Save through the store (its key normalization is platform-specific), then drop "Remotes" like a 0.9.0 file.
        await _store.SaveBindingAsync(new ProjectBinding(
            Repo, "orders",
            new LocalTargetBinding(LocalTargetKind.AppSettingsLocal, Repo + "/Api/Api.csproj", LocalFileFormat.NestedJson),
            new LocalTargetBinding(LocalTargetKind.LocalSettings, Repo + "/Fn/Fn.csproj", LocalFileFormat.FlatDictionary),
            new Dictionary<string, Uri> { ["dev"] = new("https://kv-dev.vault.azure.net/") },
            "dev"), CancellationToken.None);
        var path = Path.Combine(_root, "projects.json");
        var root = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(path))!.AsObject();
        foreach (var (_, node) in root)
        {
            node!.AsObject().Remove("Remotes");
        }

        Assert.DoesNotContain("Remotes", root.ToJsonString(), StringComparison.Ordinal);
        await File.WriteAllTextAsync(path, root.ToJsonString());

        var loaded = await _store.LoadBindingAsync(Repo, CancellationToken.None);

        Assert.Equal("orders", loaded!.Service);
        Assert.Null(loaded.Remotes);
    }
}
