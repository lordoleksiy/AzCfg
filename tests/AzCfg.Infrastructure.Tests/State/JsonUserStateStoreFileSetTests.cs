using System.Text.Json.Nodes;
using AzCfg.Core.Model;
using AzCfg.Infrastructure.State;

namespace AzCfg.Infrastructure.Tests.State;

/// <summary>ADR 0020 D2: <c>ProjectBinding.FileSet</c> is optional in projects.json; old files read as the default.</summary>
public sealed class JsonUserStateStoreFileSetTests : IDisposable
{
    private const string Repo = "C:\\repos\\svc";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "azcfg-tests-" + Guid.NewGuid().ToString("N"));
    private readonly JsonUserStateStore _store;

    public JsonUserStateStoreFileSetTests() => _store = new JsonUserStateStore(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static ProjectBinding Binding(IReadOnlyList<ProjectFileChoice>? fileSet) => new(
        Repo,
        "orders",
        new LocalTargetBinding(LocalTargetKind.AppSettingsLocal, "C:\\repos\\svc\\Api\\Api.csproj", LocalFileFormat.NestedJson),
        new LocalTargetBinding(LocalTargetKind.UserSecrets, "C:\\repos\\svc\\Api\\Api.csproj", LocalFileFormat.NestedJson),
        new Dictionary<string, Uri>(),
        "dev",
        FileSet: fileSet);

    [Fact]
    public async Task FileSet_RoundTrips()
    {
        await _store.SaveBindingAsync(Binding([new("appsettings.Development.json", false), new("appsettings.json", true)]), CancellationToken.None);

        var loaded = (await _store.LoadBindingAsync(Repo, CancellationToken.None))!.FileSet!;

        Assert.Equal([new("appsettings.Development.json", false), new("appsettings.json", true)], loaded);
    }

    [Fact]
    public async Task ProjectsJson_WithoutFileSet_LoadsAsDefault()
    {
        await _store.SaveBindingAsync(Binding([new("appsettings.json", false)]), CancellationToken.None);
        var path = Path.Combine(_root, "projects.json");
        var root = JsonNode.Parse(await File.ReadAllTextAsync(path))!.AsObject();
        foreach (var (_, node) in root)
        {
            node!.AsObject().Remove("FileSet");
        }

        await File.WriteAllTextAsync(path, root.ToJsonString());

        Assert.Null((await _store.LoadBindingAsync(Repo, CancellationToken.None))!.FileSet);
    }

    [Fact]
    public async Task FileSet_Null_StaysNull()
    {
        await _store.SaveBindingAsync(Binding(null), CancellationToken.None);

        Assert.Null((await _store.LoadBindingAsync(Repo, CancellationToken.None))!.FileSet);
    }
}
