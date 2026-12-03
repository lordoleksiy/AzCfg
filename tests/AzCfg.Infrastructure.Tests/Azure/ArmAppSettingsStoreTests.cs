using AzCfg.Infrastructure.Azure;
using Azure;

namespace AzCfg.Infrastructure.Tests.Azure;

public sealed class ArmAppSettingsStoreTests
{
    private const string App = "/subscriptions/s/resourceGroups/rg/providers/Microsoft.Web/sites/api";

    private readonly FakeClient _client = new();
    private readonly ArmAppSettingsStore _store;

    public ArmAppSettingsStoreTests() => _store = new ArmAppSettingsStore(_client);

    [Fact]
    public async Task Read_ReturnsSettingsAndStableHashETag()
    {
        _client.Set(App, null, new() { ["B"] = "2", ["A"] = "1" });

        var first = await _store.ReadAsync(App, null, CancellationToken.None);
        _client.Set(App, null, new() { ["A"] = "1", ["B"] = "2" });
        var second = await _store.ReadAsync(App, null, CancellationToken.None);

        Assert.Equal("1", first.Settings["A"]);
        Assert.StartsWith("sha256:", first.ETag);
        Assert.Equal(first.ETag, second.ETag);
    }

    [Fact]
    public async Task Read_ETagChangesWithContent()
    {
        _client.Set(App, null, new() { ["A"] = "1" });
        var before = (await _store.ReadAsync(App, null, CancellationToken.None)).ETag;
        _client.Set(App, null, new() { ["A"] = "2" });

        Assert.NotEqual(before, (await _store.ReadAsync(App, null, CancellationToken.None)).ETag);
    }

    [Fact]
    public async Task Read_Slot_IsSeparateFromProduction()
    {
        _client.Set(App, null, new() { ["A"] = "prod" });
        _client.Set(App, "stage", new() { ["A"] = "stage" });

        Assert.Equal("prod", (await _store.ReadAsync(App, null, CancellationToken.None)).Settings["A"]);
        Assert.Equal("stage", (await _store.ReadAsync(App, "stage", CancellationToken.None)).Settings["A"]);
    }

    [Fact]
    public async Task Replace_MatchingETag_WritesWholeDictionary()
    {
        _client.Set(App, "stage", new() { ["Old"] = "x" });
        var etag = (await _store.ReadAsync(App, "stage", CancellationToken.None)).ETag;

        var result = await _store.ReplaceAsync(App, "stage", new Dictionary<string, string> { ["New"] = "y" }, etag, CancellationToken.None);

        Assert.Equal(1, result.Applied);
        Assert.Empty(result.Failed);
        Assert.Equal(new Dictionary<string, string> { ["New"] = "y" }, _client.Get(App, "stage"));
    }

    [Fact]
    public async Task Replace_StaleETag_WritesNothingAndReportsKeys()
    {
        _client.Set(App, null, new() { ["A"] = "1" });
        var etag = (await _store.ReadAsync(App, null, CancellationToken.None)).ETag;
        _client.Set(App, null, new() { ["A"] = "changed" });

        var result = await _store.ReplaceAsync(App, null, new Dictionary<string, string> { ["A"] = "2", ["B"] = "3" }, etag, CancellationToken.None);

        Assert.Equal(0, result.Applied);
        Assert.Equal(["A", "B"], result.Failed);
        Assert.Equal("changed", _client.Get(App, null)["A"]);
    }

    [Fact]
    public async Task Replace_Arm412_ReturnsFailed()
    {
        _client.Set(App, null, new() { ["A"] = "1" });
        _client.UpdateError = new RequestFailedException(412, "precondition");
        var etag = (await _store.ReadAsync(App, null, CancellationToken.None)).ETag;

        var result = await _store.ReplaceAsync(App, null, new Dictionary<string, string> { ["A"] = "2" }, etag, CancellationToken.None);

        Assert.Equal(0, result.Applied);
        Assert.Equal(["A"], result.Failed);
    }

    [Fact]
    public async Task Replace_Forbidden_Propagates()
    {
        _client.UpdateError = new RequestFailedException(403, "denied");

        var ex = await Assert.ThrowsAsync<RequestFailedException>(() =>
            _store.ReplaceAsync(App, null, new Dictionary<string, string> { ["A"] = "2" }, null, CancellationToken.None));

        Assert.Equal(AzureErrorKind.Forbidden, AzureErrors.Classify(ex));
    }

    [Fact]
    public async Task Read_NotFound_Propagates() =>
        await Assert.ThrowsAsync<RequestFailedException>(() => _store.ReadAsync("/missing", null, CancellationToken.None));

    private sealed class FakeClient : IArmAppSettingsClient
    {
        private readonly Dictionary<(string, string), Dictionary<string, string>> _apps = [];

        public Exception? UpdateError { get; set; }

        public void Set(string id, string? slot, Dictionary<string, string> settings) => _apps[(id, slot ?? "")] = settings;

        public Dictionary<string, string> Get(string id, string? slot) => _apps[(id, slot ?? "")];

        public Task<IReadOnlyDictionary<string, string>> ListAsync(string resourceId, string? slot, CancellationToken ct) =>
            _apps.TryGetValue((resourceId, slot ?? ""), out var s)
                ? Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>(s))
                : throw new RequestFailedException(404, "not found");

        public Task UpdateAsync(string resourceId, string? slot, IReadOnlyDictionary<string, string> settings, CancellationToken ct)
        {
            if (UpdateError is not null)
            {
                throw UpdateError;
            }

            _apps[(resourceId, slot ?? "")] = new Dictionary<string, string>(settings);
            return Task.CompletedTask;
        }
    }
}
