using AzCfg.Cli;
using AzCfg.Core.Model;

namespace AzCfg.Cli.Tests;

public sealed class CliJsonTests
{
    private sealed record Holder(ConfigValue Value);

    [Fact]
    public void Plain_value_is_a_string()
    {
        Assert.Equal("""{"value":"blue"}""", CliJson.Serialize(new Holder(new ConfigValue.Plain("blue"))));
    }

    [Fact]
    public void Key_vault_reference_keeps_the_uri()
    {
        var json = CliJson.Serialize(new Holder(new ConfigValue.KeyVaultRef(new Uri("https://kv.vault.azure.net/secrets/db"))));

        Assert.Equal("""{"value":{"secretUri":"https://kv.vault.azure.net/secrets/db"}}""", json);
    }

    [Fact]
    public void Resolved_secret_value_is_redacted()
    {
        var json = CliJson.Serialize(new Holder(new ConfigValue.ResolvedSecret(new Uri("https://kv.vault.azure.net/secrets/db"), new SecretString("s3cret"))));

        Assert.DoesNotContain("s3cret", json);
        Assert.Contains("***", json);
        Assert.Contains("https://kv.vault.azure.net/secrets/db", json);
    }

    [Fact]
    public void Masked_serialization_hides_plain_values_of_secret_like_keys_on_every_side()
    {
        var plan = new[]
        {
            new AzCfg.Core.Sync.Change(
                AzCfg.Core.Sync.ChangeKind.Update,
                new ConfigEntry("Api:Password", ConfigScope.Service, new ConfigValue.Plain("old-CANARY")),
                new ConfigEntry("Api:Password", ConfigScope.Service, new ConfigValue.Plain("new-CANARY"))),
            new AzCfg.Core.Sync.Change(AzCfg.Core.Sync.ChangeKind.Add, null, new ConfigEntry("Api:Host", ConfigScope.Service, new ConfigValue.Plain("host"))),
        };
        var conflict = new AzCfg.Core.Sync.Conflict("Db:ConnectionString",
            new AzCfg.Core.Sync.StateItem("Db:ConnectionString", ConfigScope.Service, new AzCfg.Core.Sync.StateValue.Plain("base-CANARY")),
            new AzCfg.Core.Sync.StateItem("Db:ConnectionString", ConfigScope.Service, new AzCfg.Core.Sync.StateValue.Plain("local-CANARY")),
            null);
        var comparison = new AzCfg.Core.Sync.ConfigComparisonItem("Api:Token", AzCfg.Core.Sync.ComparisonKind.Different,
            new AzCfg.Core.Sync.ComparisonValue(false, "left-CANARY"), new AzCfg.Core.Sync.ComparisonValue(true, null));

        var json = CliJson.SerializeMasked(new { plan, conflict, comparison });

        Assert.DoesNotContain("CANARY", json, StringComparison.Ordinal);
        Assert.Contains("\"host\"", json, StringComparison.Ordinal);
        Assert.Contains("""{"type":"plain","value":"***"}""", json, StringComparison.Ordinal);
        Assert.Contains("CANARY", CliJson.Serialize(new { plan }), StringComparison.Ordinal);
    }

    [Fact]
    public void Entry_metadata_is_omitted_when_absent_and_written_when_present()
    {
        var bare = new ConfigEntry("A", ConfigScope.Service, new ConfigValue.Plain("v"));
        var tagged = bare with { ContentType = "text/plain", Tags = new Dictionary<string, string> { ["owner"] = "a" } };

        Assert.DoesNotContain("contentType", CliJson.Serialize(bare), StringComparison.Ordinal);
        Assert.DoesNotContain("tags", CliJson.SerializeMasked(bare), StringComparison.Ordinal);
        Assert.Contains("\"contentType\":\"text/plain\"", CliJson.Serialize(tagged), StringComparison.Ordinal);
        Assert.Contains("\"tags\":{\"owner\":\"a\"}", CliJson.SerializeMasked(tagged), StringComparison.Ordinal);
    }
}
