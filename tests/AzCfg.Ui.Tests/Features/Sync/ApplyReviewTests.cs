using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Application.Sync;
using Bunit;
using static AzCfg.Ui.Tests.Features.Sync.SyncFixtures;

namespace AzCfg.Ui.Tests.Features.Sync;

/// <summary>S13-5 (#94): the large Apply review shows secret actions and lets single changes be removed from this apply.</summary>
public sealed class ApplyReviewTests : SyncContext
{
    private static readonly Uri SecretUri = new("https://kv.vault.azure.net/secrets/orders--Api--Key");

    private static Change Secret(SecretAction? action, string key = "Api:Key", string? renamedFrom = null) =>
        new(ChangeKind.CreateSecret, null, new ConfigEntry(key, ConfigScope.Service, new ConfigValue.KeyVaultRef(SecretUri)), "orders--Api--Key", new SecretString(Sentinel))
        {
            SecretAction = action,
            Vault = action is null ? null : "kv.vault.azure.net",
            RenamedFrom = renamedFrom,
        };

    private static AngleSharp.Dom.IElement Apply(IRenderedComponent<AzCfg.Ui.Features.Sync.SyncMode> cut) => ButtonStartingWith(cut, "Apply");

    private IRenderedComponent<AzCfg.Ui.Features.Sync.SyncMode> OpenDialog(ProjectSession? session = null)
    {
        var cut = RenderSync(session ?? Seed(Binding()));
        Apply(cut).Click();
        Providers.WaitForAssertion(() => Assert.NotEmpty(Providers.FindAll(".az-apply")));
        return cut;
    }

    private void Remove(string key) => Providers.Find($"fluent-button[aria-label='Remove {key}']").Click();

    private bool DialogApplyDisabled() => ButtonStartingWith(Providers, "Apply").HasAttribute("disabled");

    [Fact]
    public void Dialog_IsLargeAndShowsSecretActionVaultAndRename()
    {
        Workflow.PushPlan = (b, e) => Plan(b, e, [Secret(SecretAction.NewSecret), Secret(SecretAction.LinkExisting, "Api:Copy", "Api:Old"), Secret(SecretAction.NewVersion, "Api:Ver"), Add("A", "1")]);
        OpenDialog();

        Assert.Contains("min(960px, 90vw)", Providers.Markup);
        var rows = Providers.FindAll(".az-apply-table tbody tr");
        Assert.Equal(4, rows.Count);
        Assert.Contains("New secret", Providers.Find("tr[data-key='Api:Key']").TextContent);
        Assert.Contains("kv.vault.azure.net/orders--Api--Key", Providers.Find("tr[data-key='Api:Key']").TextContent);
        Assert.Contains("Link to existing secret", Providers.Find("tr[data-key='Api:Copy']").TextContent);
        Assert.Contains("renamed from Api:Old", Providers.Find("tr[data-key='Api:Copy']").TextContent);
        Assert.Contains("New version", Providers.Find("tr[data-key='Api:Ver']").TextContent);
        Assert.Contains("1", Providers.Find("tr[data-key='A']").TextContent);
        Assert.DoesNotContain(Sentinel, Providers.Markup);
    }

    [Fact]
    public void Dialog_PlansWithoutActions_StillRenderAndCopeWithNull()
    {
        Workflow.PushPlan = (b, e) => Plan(b, e, [Secret(null), Add("A", "1")]);
        OpenDialog();

        Assert.Contains("Apply 2 changes", Providers.Markup);
        Assert.DoesNotContain("New secret", Providers.Find("tr[data-key='Api:Key']").TextContent);
        Assert.DoesNotContain(Sentinel, Providers.Markup);
    }

    [Fact]
    public void Remove_DropsTheRowAndRecomputesTotals_ApplyAppliesOnlyTheRemaining()
    {
        var cut = OpenDialog();
        Assert.Contains("Apply 2 changes", Providers.Markup);

        Remove("A");

        Providers.WaitForAssertion(() => Assert.Contains("Apply 1 change to", Providers.Markup));
        Assert.Empty(Providers.FindAll("tr[data-key='A']"));
        Assert.NotNull(Providers.Find("[data-removed='A']"));
        Click(Providers, "Apply");
        cut.WaitForAssertion(() => Assert.Single(Workflow.Applied));
        Assert.Equal(["B"], Workflow.Applied[0].Preview.Changes.Select(c => c.Key));
        Assert.Contains(Workflow.Selections, keys => keys.SetEquals(["B"]));
    }

    [Fact]
    public void Remove_ProtectedEnvironment_TypedPromptUsesTheRemainingCount()
    {
        var cut = RenderSync(Seed(Binding("prod"), env: "prod"));
        Apply(cut).Click();
        Providers.WaitForAssertion(() => Assert.NotEmpty(Providers.FindAll(".az-apply")));
        Remove("A");
        Click(Providers, "Apply");

        Providers.WaitForAssertion(() => Assert.Contains("Apply 1 change to prod?", Providers.Markup));
        Providers.Find("input.az-input").Input("prod");
        Click(Providers, "Confirm");
        cut.WaitForAssertion(() => Assert.Single(Workflow.Applied));
        Assert.Equal(["B"], Workflow.Applied[0].Preview.Changes.Select(c => c.Key));
        Assert.Equal("prod", Workflow.Applied[0].Confirmation.TypedEnvironmentName);
    }

    [Fact]
    public void RemoveEverything_DisablesApply_RestoreBringsRowsBack()
    {
        OpenDialog();
        Remove("A");
        Remove("B");

        Providers.WaitForAssertion(() => Assert.True(DialogApplyDisabled()));
        Assert.Contains("No changes left", Providers.Markup);

        Providers.Find("[data-removed='A'] fluent-button").Click();
        Providers.WaitForAssertion(() => Assert.False(DialogApplyDisabled()));
        Assert.Contains("Apply 1 change to", Providers.Markup);

        Click(Providers, "Restore all");
        Providers.WaitForAssertion(() => Assert.Contains("Apply 2 changes", Providers.Markup));
        Assert.Empty(Providers.FindAll(".az-apply-removed"));
    }

    [Fact]
    public void GlobalCheckbox_FollowsTheRemainingChanges_AndIsResetWhenItsItemsChange()
    {
        Workflow.PushPlan = (b, e) => Plan(b, e, [Add("A", "1"), Add("G", "g", ConfigScope.Global)]);
        var cut = OpenDialog();
        Assert.True(DialogApplyDisabled());
        Providers.Find(".az-apply-global input").Change(true);
        Providers.WaitForAssertion(() => Assert.False(DialogApplyDisabled()));

        Remove("A");
        Providers.WaitForAssertion(() => Assert.Contains("Apply 1 change to", Providers.Markup));
        Assert.True(Providers.Find(".az-apply-global input").HasAttribute("checked"));

        Remove("G");
        Providers.WaitForAssertion(() => Assert.Empty(Providers.FindAll(".az-apply-global")));
        Providers.Find("[data-removed='A'] fluent-button").Click();
        Providers.WaitForAssertion(() => Assert.False(DialogApplyDisabled()));
        Providers.Find("[data-removed='G'] fluent-button").Click();
        Providers.WaitForAssertion(() => Assert.NotEmpty(Providers.FindAll(".az-apply-global")));
        Assert.False(Providers.Find(".az-apply-global input").HasAttribute("checked"));
        Assert.True(DialogApplyDisabled());
        Click(Providers, "Cancel");
        Assert.Empty(Workflow.Applied);
    }

    [Fact]
    public void ExistingSecretsCheckbox_DropsWithItsRow()
    {
        Workflow.PushPlan = (b, e) => Plan(b, e, [Secret(SecretAction.NewVersion), Add("A", "1")]) with
        {
            Warnings = [new SyncWarning(SyncWarningKind.SecretExists, "Api:Key", "Key Vault secret 'orders--Api--Key' already exists in kv.vault.azure.net.")],
        };
        var cut = OpenDialog();
        Assert.True(DialogApplyDisabled());

        Remove("Api:Key");

        Providers.WaitForAssertion(() => Assert.Empty(Providers.FindAll(".az-apply-existing")));
        Assert.False(DialogApplyDisabled());
        Click(Providers, "Apply");
        cut.WaitForAssertion(() => Assert.Single(Workflow.Applied));
        Assert.Equal(["A"], Workflow.Applied[0].Preview.Changes.Select(c => c.Key));
        Assert.Equal(new ApplyConfirmation(null, false, false), Workflow.Applied[0].Confirmation);
    }

    [Fact]
    public void RemovedChanges_StayPendingInTheBasket()
    {
        var session = Seed(Binding());
        var cut = OpenDialog(session);
        Remove("A");
        Click(Providers, "Apply");

        cut.WaitForAssertion(() => Assert.Single(Workflow.Applied));
        cut.WaitForAssertion(() => Assert.Equal(2, Workflow.PushPreviews.Count));
        Assert.NotEmpty(cut.FindAll("tr[data-key='A']"));
    }
}
