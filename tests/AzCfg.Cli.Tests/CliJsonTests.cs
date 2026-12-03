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
}
