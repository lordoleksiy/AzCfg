using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Sync;
using Bunit;
using static AzCfg.Ui.Tests.Features.Sync.SyncFixtures;

namespace AzCfg.Ui.Tests.Features.Sync;

/// <summary>ADR 0018 amendment 1 in Sync › Push: the overwrite-existing-secrets checkbox gates Apply, "Keep as plain value" re-plans.</summary>
public sealed class PushExistingSecretsTests : SyncContext
{
    private static readonly Uri SecretUri = new("https://kv.vault.azure.net/secrets/orders--Api--Key");

    private static Change NewSecret() =>
        new(ChangeKind.CreateSecret, null, new ConfigEntry("Api:Key", ConfigScope.Service, new ConfigValue.KeyVaultRef(SecretUri)), "orders--Api--Key", new SecretString(Sentinel));

    private static SyncPlan ExistingPlan(ProjectBinding b, ConfigEnvironment e) => Plan(b, e, [NewSecret()]) with
    {
        Warnings = [new SyncWarning(SyncWarningKind.SecretExists, "Api:Key", "Key Vault secret 'orders--Api--Key' already exists in kv.vault.azure.net.")],
    };

    private static AngleSharp.Dom.IElement Apply(IRenderedComponent<AzCfg.Ui.Features.Sync.SyncMode> cut) => ButtonStartingWith(cut, "Apply");

    [Fact]
    public void Apply_ExistingSecret_IsNotAHardBlock_TheDialogAsks()
    {
        Workflow.PushPlan = ExistingPlan;
        var cut = RenderSync(Seed(Binding()));

        Assert.False(Apply(cut).HasAttribute("disabled"));
    }

    [Fact]
    public void Dialog_ExistingSecret_NamesVaultAndSecretAndGatesApply()
    {
        Workflow.PushPlan = ExistingPlan;
        var providers = Providers;
        var cut = RenderSync(Seed(Binding()));
        Apply(cut).Click();

        providers.WaitForAssertion(() => Assert.Contains("kv.vault.azure.net/orders--Api--Key", providers.Markup));
        Assert.True(ButtonStartingWith(providers, "Apply").HasAttribute("disabled"));
        Click(providers, "Cancel");
        Assert.Empty(Workflow.Applied);

        Apply(cut).Click();
        providers.WaitForAssertion(() => providers.Find(".az-apply-existing input").Change(true));
        Assert.False(ButtonStartingWith(providers, "Apply").HasAttribute("disabled"));
        Click(providers, "Apply");
        cut.WaitForAssertion(() => Assert.Single(Workflow.Applied));
        Assert.Equal(new ApplyConfirmation(null, false, true), Workflow.Applied[0].Confirmation);
    }

    [Fact]
    public void Dialog_NoExistingSecret_HasNoOverwriteCheckbox()
    {
        var providers = Providers;
        var cut = RenderSync(Seed(Binding()));
        Apply(cut).Click();

        providers.WaitForAssertion(() => Assert.Contains("Apply 2 changes", providers.Markup));
        Assert.Empty(providers.FindAll(".az-apply-existing"));
    }

    [Fact]
    public void KeepAsPlain_NewSecretOfSharedTarget_RePlansWithTheKeyAndOffersTheUndo()
    {
        Workflow.PushPlan = (b, e) => Plan(b, e, [NewSecret()]);
        Workflow.KeepPlainPlan = (b, e, keep) => keep.Count == 0 ? Plan(b, e, [NewSecret()]) : Plan(b, e, [Add("Api:Key", "v")]);
        var cut = RenderSync(Seed(Binding()));

        Click(cut, "Keep as plain value");

        cut.WaitForAssertion(() => Assert.Equal(["Api:Key"], Workflow.KeptPlain[^1]));
        cut.WaitForAssertion(() => Assert.Equal("Add", cut.Find("tr[data-key=\"Api:Key\"] .az-sync-kind").TextContent.Trim()));
        Assert.Empty(cut.FindAll(".az-sync-keepplain"));

        Click(cut, "Create as secret");
        cut.WaitForAssertion(() => Assert.Empty(Workflow.KeptPlain[^1]));
    }

    [Fact]
    public void KeepAsPlain_SeparateSecretsTarget_IsNotOffered()
    {
        Workflow.PushPlan = (b, e) => Plan(b with { ValuesTarget = new LocalTargetBinding(LocalTargetKind.AppSettingsLocal, ProjectId, LocalFileFormat.NestedJson) }, e, [NewSecret()]);
        var cut = RenderSync(Seed(Binding()));

        Assert.Empty(cut.FindAll(".az-sync-keepplain"));
    }
}
