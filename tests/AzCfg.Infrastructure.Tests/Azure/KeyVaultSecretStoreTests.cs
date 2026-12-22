using AzCfg.Core.Model;
using AzCfg.Infrastructure.Azure;
using Azure;
using Azure.Security.KeyVault.Secrets;

namespace AzCfg.Infrastructure.Tests.Azure;

public sealed class KeyVaultSecretStoreTests
{
    [Theory]
    [InlineData("https://v1.vault.azure.net/secrets/db--pass/abc123", "https://v1.vault.azure.net/", "db--pass", "abc123")]
    [InlineData("https://v1.vault.azure.net/secrets/db--pass", "https://v1.vault.azure.net/", "db--pass", null)]
    public async Task GetAsync_ParsesVaultNameAndVersion(string uri, string vault, string name, string? version)
    {
        var (store, clients) = Create();

        var value = await store.GetAsync(new(uri), default);

        Assert.Equal("value", value);
        var client = Assert.Single(clients);
        Assert.Equal(new Uri(vault), client.Key);
        Assert.Equal((name, version), Assert.Single(client.Value.Gets));
    }

    [Fact]
    public async Task GetAsync_ReusesClientPerVault()
    {
        var (store, clients) = Create();

        await store.GetAsync(new("https://a.vault.azure.net/secrets/x"), default);
        await store.GetAsync(new("https://a.vault.azure.net/secrets/y/1"), default);
        await store.GetAsync(new("https://b.vault.azure.net/secrets/x"), default);

        Assert.Equal(2, clients.Count);
        Assert.Equal(2, clients[new("https://a.vault.azure.net/")].Gets.Count);
    }

    [Fact]
    public async Task SetAsync_ReturnsUriOfNewVersion()
    {
        var (store, clients) = Create();
        var vault = new Uri("https://v1.vault.azure.net/");

        var uri = await store.SetAsync(vault, "db--pass", "s3cret", default);

        Assert.Equal(new("https://v1.vault.azure.net/secrets/db--pass/v2"), uri);
        Assert.Equal(("db--pass", "s3cret"), Assert.Single(clients[vault].Sets));
    }

    [Theory]
    [InlineData("https://v1.vault.azure.net/secrets/db--pass", true)]
    [InlineData("https://v1.vault.azure.net/secrets/db--pass/v1", true)]
    [InlineData("https://v1.vault.azure.net/secrets/db--pass/old", false)]
    [InlineData("https://v1.vault.azure.net/secrets/none", false)]
    public async Task ExistsAsync_ListsVersionPropertiesOnly(string uri, bool expected)
    {
        var (store, clients) = Create();

        Assert.Equal(expected, await store.ExistsAsync(new(uri), default));

        Assert.Empty(clients.Values.Single().Gets);
    }

    [Theory]
    [InlineData("https://v1.vault.azure.net/secrets/off", false)]
    [InlineData("https://v1.vault.azure.net/secrets/off/V1", false)]
    [InlineData("https://v1.vault.azure.net/secrets/newestoff", false)]
    [InlineData("https://v1.vault.azure.net/secrets/newestoff/v1", true)]
    [InlineData("https://v1.vault.azure.net/secrets/newestoff/V2", false)]
    [InlineData("https://v1.vault.azure.net/secrets/newestoffon", true)]
    [InlineData("https://v1.vault.azure.net/secrets/db--pass/V1", true)]
    public async Task ExistsAsync_DisabledVersionsDoNotCount(string uri, bool expected)
    {
        var (store, _) = Create();

        Assert.Equal(expected, await store.ExistsAsync(new(uri), default));
    }

    [Theory]
    [InlineData("https://v1.vault.azure.net/secrets/db--pass", SecretPresence.Enabled)]
    [InlineData("https://v1.vault.azure.net/secrets/db--pass/v1", SecretPresence.Enabled)]
    [InlineData("https://v1.vault.azure.net/secrets/db--pass/old", SecretPresence.Missing)]
    [InlineData("https://v1.vault.azure.net/secrets/none", SecretPresence.Missing)]
    [InlineData("https://v1.vault.azure.net/secrets/off", SecretPresence.Disabled)]
    [InlineData("https://v1.vault.azure.net/secrets/off/V1", SecretPresence.Disabled)]
    [InlineData("https://v1.vault.azure.net/secrets/newestoff", SecretPresence.Disabled)]
    [InlineData("https://v1.vault.azure.net/secrets/newestoff/v1", SecretPresence.Enabled)]
    [InlineData("https://v1.vault.azure.net/secrets/newestoffon", SecretPresence.Enabled)]
    public async Task GetPresenceAsync_TellsDisabledFromMissing_WithoutReadingValues(string uri, SecretPresence expected)
    {
        var (store, clients) = Create();

        Assert.Equal(expected, await store.GetPresenceAsync(new(uri), default));

        Assert.Empty(clients.Values.Single().Gets);
    }

    [Fact]
    public async Task GetPresenceAsync_Other_failures_propagate()
    {
        var (store, _) = Create();

        await Assert.ThrowsAsync<RequestFailedException>(() => store.GetPresenceAsync(new("https://v1.vault.azure.net/secrets/forbidden"), default));
    }

    [Fact]
    public async Task ExistsAsync_Other_failures_propagate()
    {
        var (store, _) = Create();

        await Assert.ThrowsAsync<RequestFailedException>(() => store.ExistsAsync(new("https://v1.vault.azure.net/secrets/forbidden"), default));
    }

    [Fact]
    public async Task ListNamesAsync_ReturnsNamesAndEnabledFlagSortedOverAllPages_WithoutReadingValues()
    {
        var (store, clients) = Create();
        var vault = new Uri("https://v1.vault.azure.net/");

        var names = await store.ListNamesAsync(vault, default);

        Assert.Equal([new SecretNameInfo("alpha", true), new("beta", false), new("Gamma", true)], names);
        Assert.Empty(clients[vault].Gets);
    }

    [Fact]
    public async Task ListNamesAsync_CarriesUpdatedOn()
    {
        var (store, _) = Create();

        var names = await store.ListNamesAsync(new Uri("https://dated.vault.azure.net/"), default);

        Assert.Equal(new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero), Assert.Single(names).UpdatedOn);
    }

    [Fact]
    public async Task ListNamesAsync_ForbiddenVault_Throws()
    {
        var (store, _) = Create();

        await Assert.ThrowsAsync<RequestFailedException>(() => store.ListNamesAsync(new("https://forbidden.vault.azure.net/"), default));
    }

    private static (KeyVaultSecretStore Store, Dictionary<Uri, FakeSecretClient> Clients) Create()
    {
        Dictionary<Uri, FakeSecretClient> clients = [];
        return (new(vault => clients[vault] = new(vault)), clients);
    }

    private sealed class FakeSecretClient(Uri vault) : SecretClient
    {
        public List<(string Name, string? Version)> Gets { get; } = [];
        public List<(string Name, string Value)> Sets { get; } = [];

        public override Task<Response<KeyVaultSecret>> GetSecretAsync(string name, string? version = null, CancellationToken cancellationToken = default)
        {
            Gets.Add((name, version));
            return Task.FromResult(Response.FromValue(Secret(name, "v1", "value"), null!));
        }

        public override AsyncPageable<SecretProperties> GetPropertiesOfSecretsAsync(CancellationToken cancellationToken = default)
        {
            if (vault.Host.StartsWith("forbidden", StringComparison.Ordinal))
            {
                throw new RequestFailedException(403, "denied");
            }

            if (vault.Host.StartsWith("dated", StringComparison.Ordinal))
            {
                var dated = SecretModelFactory.SecretProperties(new($"{vault}secrets/dated"), vault, "dated", updatedOn: new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero));
                return AsyncPageable<SecretProperties>.FromPages([Page<SecretProperties>.FromValues([dated], null, null!)]);
            }

            SecretProperties Named(string name, bool enabled)
            {
                var props = SecretModelFactory.SecretProperties(new($"{vault}secrets/{name}"), vault, name);
                props.Enabled = enabled;
                return props;
            }

            return AsyncPageable<SecretProperties>.FromPages([
                Page<SecretProperties>.FromValues([Named("Gamma", true), Named("beta", false)], "next", null!),
                Page<SecretProperties>.FromValues([Named("alpha", true)], null, null!),
            ]);
        }

        public override AsyncPageable<SecretProperties> GetPropertiesOfSecretVersionsAsync(string name, CancellationToken cancellationToken = default)
        {
            if (name == "forbidden")
            {
                throw new RequestFailedException(403, "denied");
            }

            if (name == "none")
            {
                throw new RequestFailedException(404, "not found");
            }

            var t0 = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            SecretProperties Version(string v, bool enabled, int day)
            {
                var props = SecretModelFactory.SecretProperties(new($"{vault}secrets/{name}/{v}"), vault, name, v, createdOn: t0.AddDays(day));
                props.Enabled = enabled;
                return props;
            }

            var versions = name switch
            {
                "off" => [Version("v1", false, 0)],
                // The newest version is listed first in one case and last in the other, so list order must not matter.
                "newestoff" => [Version("v2", false, 1), Version("v1", true, 0)],
                "newestoffon" => [Version("v1", false, 0), Version("v2", true, 1)],
                _ => new List<SecretProperties> { SecretModelFactory.SecretProperties(new($"{vault}secrets/{name}/v1"), vault, name, "v1") },
            };
            return AsyncPageable<SecretProperties>.FromPages([Page<SecretProperties>.FromValues(versions, null, null!)]);
        }

        public override Task<Response<KeyVaultSecret>> SetSecretAsync(string name, string value, CancellationToken cancellationToken = default)
        {
            Sets.Add((name, value));
            return Task.FromResult(Response.FromValue(Secret(name, "v2", value), null!));
        }

        private KeyVaultSecret Secret(string name, string version, string value) =>
            SecretModelFactory.KeyVaultSecret(SecretModelFactory.SecretProperties(new($"{vault}secrets/{name}/{version}"), vault, name, version), value);
    }
}
