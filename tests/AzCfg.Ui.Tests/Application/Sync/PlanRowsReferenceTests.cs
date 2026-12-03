using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Sync;

namespace AzCfg.Ui.Tests.Application.Sync;

public sealed class PlanRowsReferenceTests
{
    private static readonly Uri SecretUri = new("https://kv.vault.azure.net/secrets/crm--Api--Key");

    private static ProjectBinding Binding()
    {
        LocalTargetBinding target = new(LocalTargetKind.UserSecrets, "C:/src/Crm/Crm.csproj", LocalFileFormat.NestedJson);
        return new("C:/src/Crm", "crm", target, target, new Dictionary<string, Uri>());
    }

    private static ChangeRow Row(Change change) =>
        PlanRows.Changes(new SyncPlan(Binding(), new("dev", new Uri("https://dev.azconfig.io"), null, false), [change], [], false, false)).Single();

    [Fact]
    public void KeyVaultRefAdd_IsAReference()
    {
        var row = Row(new(ChangeKind.Add, null, new ConfigEntry("Api:Key", ConfigScope.Service, new ConfigValue.KeyVaultRef(SecretUri))));

        Assert.True(row.IsReference);
        Assert.True(row.IsKeyVault);
        Assert.Equal("crm--Api--Key", row.SecretName);
        Assert.Null(row.After);
    }

    [Fact]
    public void PlainAdd_IsNotKeyVault() =>
        Assert.False(Row(new(ChangeKind.Add, null, new ConfigEntry("A", ConfigScope.Service, new ConfigValue.Plain("1")))).IsKeyVault);

    [Fact]
    public void CreateSecret_IsKeyVault() =>
        Assert.True(Row(new(ChangeKind.CreateSecret, null, null, "crm--A", new SecretString("x"))).IsKeyVault);
}
