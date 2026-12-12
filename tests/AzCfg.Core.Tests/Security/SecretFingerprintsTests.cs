using System.Collections.Concurrent;
using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Core.Security;

namespace AzCfg.Core.Tests.Security;

/// <summary>Key Vault fingerprint cache (ADR 0019 amendment, decision 16): fingerprints only, values are never kept.</summary>
public sealed class SecretFingerprintsTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly Uri Vault = new("https://kv.vault.azure.net/");
    private static readonly Uri Versioned = new("https://kv.vault.azure.net/secrets/Db--Password/abc123");
    private static readonly Uri Versionless = new("https://kv.vault.azure.net/secrets/Api--Key");
    private static readonly Uri OtherVersionless = new("https://kv.vault.azure.net/secrets/Smtp--Password");
    private static readonly DateTimeOffset Monday = new(2026, 12, 7, 0, 0, 0, TimeSpan.Zero);

    private sealed class CountingStore : ISecretStore
    {
        private int _inFlight;

        public ConcurrentDictionary<Uri, string> Values { get; } = new();
        public ConcurrentQueue<Uri> Gets { get; } = new();
        public ConcurrentQueue<Uri> Lists { get; } = new();
        public List<SecretNameInfo> Names { get; } = [];
        public bool ListThrows { get; set; }
        public TimeSpan Delay { get; set; }
        public int MaxInFlight { get; private set; }

        public async Task<string> GetAsync(Uri secretUri, CancellationToken ct)
        {
            var now = Interlocked.Increment(ref _inFlight);
            lock (Gets)
            {
                MaxInFlight = Math.Max(MaxInFlight, now);
            }

            Gets.Enqueue(secretUri);
            await Task.Delay(Delay, ct);
            Interlocked.Decrement(ref _inFlight);
            return Values.GetValueOrDefault(secretUri, "AZCFG-TEST-SECRET-7f3a");
        }

        public Task<IReadOnlyList<SecretNameInfo>> ListNamesAsync(Uri vaultUri, CancellationToken ct)
        {
            Lists.Enqueue(vaultUri);
            return ListThrows ? throw new UnauthorizedAccessException("no list permission") : Task.FromResult<IReadOnlyList<SecretNameInfo>>([.. Names]);
        }

        public Task<Uri> SetAsync(Uri vaultUri, string name, string value, CancellationToken ct) => throw new NotSupportedException();

        public Task<bool> ExistsAsync(Uri secretUri, CancellationToken ct) => throw new NotSupportedException();
    }

    private static SecretFingerprints Create(CountingStore store) => new(store, new HmacSecretFingerprinter(new byte[32]));

    [Fact]
    public async Task Fingerprint_MatchesTheFingerprinterOfTheValue()
    {
        var store = new CountingStore();
        store.Values[Versioned] = "s3cret";

        var result = await Create(store).FingerprintAsync([Versioned], Ct);

        Assert.Equal(new HmacSecretFingerprinter(new byte[32]).Fingerprint(new SecretString("s3cret")), result[Versioned]);
    }

    [Fact]
    public async Task VersionedUri_IsReadOnce_ForTheProcess()
    {
        var store = new CountingStore();
        var cache = Create(store);

        var first = await cache.FingerprintAsync([Versioned, Versioned], Ct);
        var second = await cache.FingerprintAsync([Versioned], Ct);

        Assert.Single(store.Gets);
        Assert.Empty(store.Lists);
        Assert.Equal(first[Versioned], second[Versioned]);
    }

    [Fact]
    public async Task VersionlessUri_Unchanged_SecondReadListsTheVaultOnly()
    {
        var store = new CountingStore();
        store.Names.Add(new SecretNameInfo("Api--Key", true) { UpdatedOn = Monday });
        var cache = Create(store);

        await cache.FingerprintAsync([Versionless], Ct);
        await cache.FingerprintAsync([Versionless], Ct);

        Assert.Single(store.Gets);
        Assert.Equal([Vault, Vault], store.Lists);
    }

    [Fact]
    public async Task VersionlessUri_UpdatedOnChanged_ReReadsOnlyThatSecret()
    {
        var store = new CountingStore();
        store.Names.AddRange([new SecretNameInfo("api--key", true) { UpdatedOn = Monday }, new SecretNameInfo("Smtp--Password", true) { UpdatedOn = Monday }]);
        var cache = Create(store);
        var before = await cache.FingerprintAsync([Versionless, OtherVersionless], Ct);

        store.Names[0] = new SecretNameInfo("api--key", true) { UpdatedOn = Monday.AddHours(1) };
        store.Values[Versionless] = "rotated";
        var after = await cache.FingerprintAsync([Versionless, OtherVersionless], Ct);

        Assert.Equal(3, store.Gets.Count);
        Assert.Equal(2, store.Gets.Count(u => u == Versionless));
        Assert.NotEqual(before[Versionless], after[Versionless]);
        Assert.Equal(before[OtherVersionless], after[OtherVersionless]);
    }

    [Fact]
    public async Task VersionlessUri_NotListed_IsReadEveryTime()
    {
        var store = new CountingStore();
        var cache = Create(store);

        await cache.FingerprintAsync([Versionless], Ct);
        await cache.FingerprintAsync([Versionless], Ct);

        Assert.Equal(2, store.Gets.Count);
    }

    [Fact]
    public async Task ListFailure_FallsBackToReadingEachSecret()
    {
        var store = new CountingStore { ListThrows = true };
        store.Names.Add(new SecretNameInfo("Api--Key", true) { UpdatedOn = Monday });
        var cache = Create(store);

        await cache.FingerprintAsync([Versionless], Ct);
        var result = await cache.FingerprintAsync([Versionless], Ct);

        Assert.Equal(2, store.Gets.Count);
        Assert.True(result.ContainsKey(Versionless));
    }

    [Fact]
    public async Task Clear_ForcesTheNextReadToGetEverySecret()
    {
        var store = new CountingStore();
        store.Names.Add(new SecretNameInfo("Api--Key", true) { UpdatedOn = Monday });
        var cache = Create(store);
        await cache.FingerprintAsync([Versioned, Versionless], Ct);

        cache.Clear();
        await cache.FingerprintAsync([Versioned, Versionless], Ct);

        Assert.Equal(4, store.Gets.Count);
    }

    [Fact]
    public async Task FirstLoad_RunsInParallel_AtMostFourAtATime()
    {
        var store = new CountingStore { Delay = TimeSpan.FromMilliseconds(30) };
        Uri[] uris = [.. Enumerable.Range(0, 12).Select(i => new Uri($"https://kv.vault.azure.net/secrets/s{i}/v{i}"))];

        var result = await Create(store).FingerprintAsync(uris, Ct);

        Assert.Equal(12, result.Count);
        Assert.InRange(store.MaxInFlight, 2, SecretFingerprints.MaxParallelReads);
        Assert.Equal(4, SecretFingerprints.MaxParallelReads);
    }

    [Fact]
    public async Task ReadFailure_IsThrown_AndNothingIsCached()
    {
        var store = new FailingOnceStore();
        var cache = Create(store);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => cache.FingerprintAsync([Versioned], Ct));
        var result = await cache.FingerprintAsync([Versioned], Ct);

        Assert.True(result.ContainsKey(Versioned));
    }

    private static SecretFingerprints Create(FailingOnceStore store) => new(store, new HmacSecretFingerprinter(new byte[32]));

    private sealed class FailingOnceStore : ISecretStore
    {
        private int _calls;

        public Task<string> GetAsync(Uri secretUri, CancellationToken ct) =>
            Interlocked.Increment(ref _calls) == 1 ? throw new UnauthorizedAccessException("forbidden") : Task.FromResult("v");

        public Task<IReadOnlyList<SecretNameInfo>> ListNamesAsync(Uri vaultUri, CancellationToken ct) => throw new NotSupportedException();

        public Task<Uri> SetAsync(Uri vaultUri, string name, string value, CancellationToken ct) => throw new NotSupportedException();

        public Task<bool> ExistsAsync(Uri secretUri, CancellationToken ct) => throw new NotSupportedException();
    }
}
