using AzCfg.Core.Model;

namespace AzCfg.Cli.Tests.Scenario;

/// <summary>ADR 0018: a new user-secrets key is pushed as a Key Vault secret + reference, edit JSON references existing secrets, global keys are deleted only explicitly.</summary>
public sealed class SecretsOnPushScenarioTests
{
    private const string Store = "https://orders-dev.azconfig.io";
    private const string Vault = "https://kv-orders-dev.vault.azure.net";
    private const string Canary = "CANARY-new-s3cret";

    [Fact]
    public async Task New_key_only_in_user_secrets_is_pushed_as_a_key_vault_secret_and_reference()
    {
        var host = await BoundHostAsync();
        host.Files.SetLocal("Api:Key", Canary);
        List<string> outputs = [];

        var (exit, output) = await host.RunAsync("plan");
        Assert.Equal(0, exit);
        outputs.Add(output);
        ScenarioOutput.AssertLine(output, "Add secret", "Api:Key", "orders--Api--Key");

        (exit, output) = await host.RunAsync("plan", "--json");
        Assert.Equal(0, exit);
        outputs.Add(output);
        Assert.Equal([("createSecret", "service", "Api:Key", "Development", null)], ScenarioJson.Changes(ScenarioJson.Parse(output)));

        (exit, output) = await host.RunAsync("push", "--yes", "--json");
        Assert.Equal(0, exit);
        outputs.Add(output);
        ScenarioJson.AssertApplied(output, 1);

        var setting = host.AppConfig.Get(Store, "orders:Api:Key", "Development")!;
        Assert.Null(setting.Text);
        var reference = Assert.IsType<ConfigValue.KeyVaultRef>(setting.Value);
        Assert.Equal(Canary, host.Secrets.Value(reference.SecretUri));
        Assert.DoesNotContain(Canary, string.Join('\n', outputs));
        Assert.DoesNotContain(host.AppConfig.Settings(Store), s => s.Text == Canary);
    }

    [Fact]
    public async Task Edit_references_an_existing_secret_and_fails_for_a_missing_one()
    {
        var host = await BoundHostAsync();
        host.Secrets.Add(Vault, "shared--Token", "tok-value");

        var (exit, output) = await host.RunAsync("edit", "--secret", "Token=shared--Token", "--yes");
        Assert.Equal(0, exit);
        Assert.Contains("Add reference", output);
        Assert.DoesNotContain("tok-value", output);
        Assert.IsType<ConfigValue.KeyVaultRef>(host.AppConfig.Get(Store, "orders:Token", "Development")!.Value);

        var ex = await Assert.ThrowsAsync<ArgumentException>(() => host.RunAsync("edit", "--secret", "Other=missing", "--yes"));
        Assert.Contains("Other", ex.Message);
        Assert.Contains("missing", ex.Message);
        Assert.Null(host.AppConfig.Get(Store, "orders:Other", "Development"));
    }

    [Fact]
    public async Task Global_key_deleted_locally_is_deleted_only_with_delete_and_an_explicit_global_key()
    {
        var host = new ScenarioHost();
        host.Discovery.AddStore("appcs-orders-dev", Store);
        host.AppConfig.Set(Store, "orders:Db:Host", "dev-db", "Development");
        host.AppConfig.Set(Store, "global:Logging:Level", "Information", "Development");
        Assert.Equal(0, (await host.RunAsync("init", "--yes", "--label", "Development")).Exit);
        Assert.Equal(0, (await host.RunAsync("pull", "--yes", "--json")).Exit);
        host.Files.RemoveLocal("Logging:Level");

        var (exit, output) = await host.RunAsync("push", "--delete", "--yes", "--json");
        Assert.Equal(0, exit);
        ScenarioJson.AssertApplied(output, 0);
        Assert.NotNull(host.AppConfig.Get(Store, "global:Logging:Level", "Development"));

        (exit, output) = await host.RunAsync("plan", "--delete", "--json");
        Assert.Equal(0, exit);
        Assert.Contains(("deleteSkipped", "Logging:Level"), ScenarioJson.Warnings(ScenarioJson.Parse(output)));

        (exit, output) = await host.RunAsync("plan", "--delete", "--key", "global:Logging:Level", "--json");
        Assert.Equal(0, exit);
        var plan = ScenarioJson.Parse(output);
        Assert.Equal([("delete", "global", "Logging:Level", "Development", "Development")], ScenarioJson.Changes(plan));
        Assert.True(plan.GetProperty("touchesGlobal").GetBoolean());

        (exit, output) = await host.RunAsync("push", "--delete", "--key", "global:Logging:Level", "--yes", "--json");
        Assert.Equal(0, exit);
        ScenarioJson.AssertApplied(output, 1);
        Assert.Null(host.AppConfig.Get(Store, "global:Logging:Level", "Development"));
        Assert.NotNull(host.AppConfig.Get(Store, "orders:Db:Host", "Development"));
    }

    /// <summary>Values in <c>appsettings.json</c>, secrets in user-secrets (a separate secrets target); one reference already names the vault.</summary>
    internal static async Task<ScenarioHost> BoundHostAsync()
    {
        var host = new ScenarioHost { AppSettings = new InMemoryAppSettingsTarget() };
        host.Discovery.AddStore("appcs-orders-dev", Store);
        host.AppConfig.Set(Store, "orders:Api:Url", "https://api", "Development");
        host.AppConfig.SetSecretReference(Store, "orders:Db:Password", host.Secrets.Add(Vault, "orders--Db--Password", "old"), "Development");

        Assert.Equal(0, (await host.RunAsync("init", "--yes", "--label", "Development")).Exit);
        Assert.Equal(0, (await host.RunAsync("pull", "--yes", "--json")).Exit);
        Assert.Equal(0, (await host.RunAsync("config", "set", "project.values", "appsettings:Orders", "--json")).Exit);
        Assert.Equal(0, (await host.RunAsync("pull", "--force", "--json")).Exit);
        return host;
    }
}
