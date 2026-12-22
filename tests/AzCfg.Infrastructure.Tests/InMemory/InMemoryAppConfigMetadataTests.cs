using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Infrastructure.InMemory;

namespace AzCfg.Infrastructure.Tests.InMemory;

/// <summary>ADR 0018 amendment 1, A3: the in-memory store keeps tags and content type like <c>AppConfigStore</c>.</summary>
public sealed class InMemoryAppConfigMetadataTests
{
    private const string Store = "https://dev.azconfig.io";
    private static readonly ConfigEnvironment Env = new("dev", new Uri(Store), null, false);
    private static readonly Uri SecretUri = new("https://kv.vault.azure.net/secrets/crm--K/v1");
    private static readonly Dictionary<string, string> Tags = new() { ["owner"] = "a" };

    private static async Task<ConfigEntry> ReadAsync(InMemoryAppConfig config) =>
        (await config.ReadAsync(Env, "crm", CancellationToken.None).ToListAsync()).Single();

    [Fact]
    public async Task Read_ReturnsTagsAndContentType_NullWhenAbsent()
    {
        var config = new InMemoryAppConfig();
        config.Set(Store, "crm:K", "v", contentType: "text/plain", tags: Tags);

        var entry = await ReadAsync(config);
        Assert.Equal("text/plain", entry.ContentType);
        Assert.Equal(Tags, entry.Tags);

        var bare = new InMemoryAppConfig();
        bare.Set(Store, "crm:K", "v");
        var plain = await ReadAsync(bare);
        Assert.Null(plain.ContentType);
        Assert.Null(plain.Tags);
    }

    [Fact]
    public async Task Update_PlainToPlain_KeepsTagsAndContentType()
    {
        var config = new InMemoryAppConfig();
        config.Set(Store, "crm:K", "v", contentType: "text/plain", tags: Tags);
        var before = await ReadAsync(config);

        await config.ApplyAsync(Env, "crm", [new(ChangeKind.Update, before, new("K", ConfigScope.Service, new ConfigValue.Plain("w")))], CancellationToken.None);

        var after = await ReadAsync(config);
        Assert.Equal(("w", "text/plain"), (((ConfigValue.Plain)after.Value).Value, after.ContentType));
        Assert.Equal(Tags, after.Tags);
    }

    [Fact]
    public async Task Update_PlainToReferenceAndBack_KeepsTagsButNotTheContentType()
    {
        var config = new InMemoryAppConfig();
        config.Set(Store, "crm:K", "v", contentType: "text/plain", tags: Tags);
        var before = await ReadAsync(config);
        await config.ApplyAsync(Env, "crm", [new(ChangeKind.Update, before, new("K", ConfigScope.Service, new ConfigValue.KeyVaultRef(SecretUri)))], CancellationToken.None);

        var reference = await ReadAsync(config);
        Assert.Null(reference.ContentType);
        Assert.Equal(Tags, reference.Tags);

        await config.ApplyAsync(Env, "crm", [new(ChangeKind.Update, reference, new("K", ConfigScope.Service, new ConfigValue.Plain("x")))], CancellationToken.None);
        var back = await ReadAsync(config);
        Assert.Null(back.ContentType);
        Assert.Equal(Tags, back.Tags);
    }
}
