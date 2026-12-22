using AzCfg.Core.Model;
using AzCfg.Infrastructure.State;

namespace AzCfg.Infrastructure.Tests.State;

public sealed class JsonUserStateStoreListBindingsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("azcfg-state").FullName;

    [Fact]
    public async Task ListBindings_ReturnsAllByPath_AndNoneWithoutAFile()
    {
        var store = new JsonUserStateStore(_root);
        Assert.Empty(await store.ListBindingsAsync(default));

        foreach (var name in new[] { "b", "a" })
        {
            var target = new LocalTargetBinding(LocalTargetKind.UserSecrets, $"/{name}/P.csproj", LocalFileFormat.NestedJson);
            await store.SaveBindingAsync(new($"/{name}", name, target, target, new Dictionary<string, Uri>()), default);
        }

        Assert.Equal(["a", "b"], (await store.ListBindingsAsync(default)).Select(b => b.Service));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
