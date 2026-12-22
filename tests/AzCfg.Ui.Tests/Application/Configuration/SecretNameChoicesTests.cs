using AzCfg.Core.Model;
using AzCfg.Ui.Application.Configuration;
using AzCfg.Ui.Tests.Features.Browse.Fakes;


namespace AzCfg.Ui.Tests.Application.Configuration;

/// <summary>What the secret picker offers: enabled names of the environment's vault, or the reason the vault cannot be listed.</summary>
public sealed class SecretNameChoicesTests
{
    private static readonly ConfigEnvironment Env = new("stage", new Uri("https://stage.azconfig.io"), null, false);

    private static ProjectBinding Binding()
    {
        var target = new LocalTargetBinding(LocalTargetKind.UserSecrets, "C:/src/Crm/Crm.csproj", LocalFileFormat.NestedJson);
        return new ProjectBinding("C:/src/Crm", "crm", target, target, new Dictionary<string, Uri>(), "dev");
    }

    private static Task<SecretNameChoices> LoadAsync(FakeSecretNameCatalog catalog) =>
        SecretNameChoices.LoadAsync(new FakeOperationRunner(), catalog, Binding(), Env, CancellationToken.None);

    [Fact]
    public async Task LoadAsync_OffersEnabledNamesOnly_ForTheTargetEnvironment()
    {
        var catalog = new FakeSecretNameCatalog { Names = { new("a--key", true), new("b--disabled", false), new("c--key", true) } };

        var choices = await LoadAsync(catalog);

        Assert.Equal(["a--key", "c--key"], choices.Names);
        Assert.Null(choices.Error);
        Assert.Equal(["stage"], catalog.Environments);
    }

    [Fact]
    public async Task LoadAsync_ListingFails_ReportsTheReasonWithoutNames()
    {
        var choices = await LoadAsync(new FakeSecretNameCatalog { Failure = new InvalidOperationException("403 forbidden") });

        Assert.Empty(choices.Names);
        Assert.Contains(nameof(InvalidOperationException), choices.Error);
    }

    [Fact]
    public async Task LoadAsync_UnknownVault_SaysSo()
    {
        var choices = await LoadAsync(new FakeSecretNameCatalog { VaultKnown = false });

        Assert.Empty(choices.Names);
        Assert.Equal("no Key Vault is known for stage yet", choices.Error);
    }

    [Fact]
    public async Task Find_IsCaseInsensitiveAndOnlyFindsListedNames()
    {
        var choices = await LoadAsync(new FakeSecretNameCatalog { Names = { new("Crm--Key", true), new("off", false) } });

        Assert.Equal("Crm--Key", choices.Find("crm--key"));
        Assert.Null(choices.Find("off"));
        Assert.Null(choices.Find(null));
    }
}
