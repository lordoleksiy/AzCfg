using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Sync;

namespace AzCfg.Ui.Tests.Application.Sync;

/// <summary>Rows carry the secret action, vault and rename of a change (ADR 0018 amendment 2, B1/B3); null while Core does not say.</summary>
public sealed class PlanRowsSecretActionTests
{
    private static readonly Uri Uri = new("https://kv.vault.azure.net/secrets/shared--key");

    private static ProjectBinding Binding()
    {
        var target = new LocalTargetBinding(LocalTargetKind.UserSecrets, "C:/src/Crm/Crm.csproj", LocalFileFormat.NestedJson);
        return new ProjectBinding("C:/src/Crm", "crm", target, target, new Dictionary<string, Uri>(), "dev");
    }

    private static SyncPlan Plan(params Change[] changes) =>
        new(Binding(), new ConfigEnvironment("dev", new Uri("https://dev.azconfig.io"), null, false), changes, [], false, false);

    [Fact]
    public void Changes_LinkedReference_CarriesActionVaultSecretAndRename()
    {
        var change = new Change(ChangeKind.Add, null, new ConfigEntry("Api:Key", ConfigScope.Service, new ConfigValue.KeyVaultRef(Uri)), "shared--key")
        {
            SecretAction = SecretAction.LinkExisting,
            Vault = "kv.vault.azure.net",
            RenamedFrom = "Api:Old",
        };

        var row = Assert.Single(PlanRows.Changes(Plan(change)));

        Assert.Equal((SecretAction.LinkExisting, "kv.vault.azure.net", "shared--key", "Api:Old"), (row.Action, row.Vault, row.SecretName, row.RenamedFrom));
        Assert.True(row.IsAutoLinked);
        Assert.True(row.IsNewKey);
    }

    [Fact]
    public void Changes_WithoutAction_HasNoActionOrVault_AndTheValueNeverLeaksIntoTheRow()
    {
        var change = new Change(ChangeKind.CreateSecret, null, new ConfigEntry("Api:Key", ConfigScope.Service, new ConfigValue.KeyVaultRef(Uri)), "shared--key", new SecretString("AZCFG-TEST-SECRET-7f3a"));

        var row = Assert.Single(PlanRows.Changes(Plan(change)));

        Assert.Null(row.Action);
        Assert.Null(row.Vault);
        Assert.Null(row.RenamedFrom);
        Assert.False(row.IsAutoLinked);
        Assert.True(row.CanLinkExisting);
        Assert.DoesNotContain("AZCFG-TEST-SECRET-7f3a", row.ToString());
    }

    [Fact]
    public void Changes_VaultFallsBackToTheReferenceHost()
    {
        var change = new Change(ChangeKind.CreateSecret, null, new ConfigEntry("Api:Key", ConfigScope.Service, new ConfigValue.KeyVaultRef(Uri)), "shared--key") { SecretAction = SecretAction.NewSecret };

        Assert.Equal("kv.vault.azure.net", Assert.Single(PlanRows.Changes(Plan(change))).Vault);
    }
}
