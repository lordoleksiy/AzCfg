using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Plans;
using AzCfg.Core.Sync;
using AzCfg.Ui.Features.PlanReview;
using Bunit;
using static AzCfg.Ui.Tests.Application.PlanReview.PlanFixtures;

namespace AzCfg.Ui.Tests.Features.PlanReview;

public sealed class PlanReviewApplyUiTests : PlanReviewContext
{
    private static ScopedKey Svc(string key) => new(ConfigScope.Service, key);

    private async Task<IRenderedComponent<PlanReviewTab>> OpenWith(params PlanCheckRow[] rows)
    {
        Plans.OnCheck = (_, _) => Check(rows);
        return await OpenFileAsync();
    }

    private void OpenReview(IRenderedComponent<PlanReviewTab> cut)
    {
        ButtonOf(cut, "Review and apply").Click();
        Providers.WaitForAssertion(() => Assert.NotEmpty(Providers.FindAll(".az-apply")));
    }

    [Fact]
    public async Task ReviewAndApply_OpensTheExistingApplyReview_WithTheSelectedChangesOnly()
    {
        var cut = await OpenWith(Row("A", PlanStatus.Ready), Row("B", PlanStatus.Ready, "2"), Blocked("C", PlanReason.Stale, "changed"));
        BoxOf(cut, "B").Change(false);

        OpenReview(cut);

        Assert.Contains("Apply to stage", Providers.Markup);
        Assert.Equal(["A"], Providers.FindAll(".az-apply-table tbody tr").Select(r => r.GetAttribute("data-key")));
        Assert.Empty(Plans.Applies);
    }

    [Fact]
    public async Task Apply_CallsTheServiceWithTheSelectedRows_AndShowsTheResult()
    {
        var cut = await OpenWith(Row("A", PlanStatus.Ready), Row("B", PlanStatus.Ready, "2"));
        OpenReview(cut);

        ClickButton(Providers, "Apply");

        cut.WaitForAssertion(() => Assert.Single(Plans.Applies));
        Assert.Equal(new HashSet<ScopedKey> { Svc("A"), Svc("B") }, Plans.Applies[0].Selected);
        Assert.Equal(new ApplyOptions(), Plans.Applies[0].Options);
        cut.WaitForAssertion(() => Assert.Contains("Applied 2 changes to stage.", cut.Find("[role=status].fluent-messagebar, fluent-message-bar").TextContent));
        Assert.Equal(["Applied", "Applied"], cut.FindAll(".az-plan-outcome").Select(o => o.TextContent.Trim()));
    }

    [Fact]
    public async Task RemovingARowInTheReview_DropsItFromTheApply()
    {
        var cut = await OpenWith(Row("A", PlanStatus.Ready), Row("B", PlanStatus.Ready, "2"));
        OpenReview(cut);

        Providers.Find("fluent-button[aria-label='Remove A']").Click();
        ClickButton(Providers, "Apply");

        cut.WaitForAssertion(() => Assert.Single(Plans.Applies));
        Assert.Equal([Svc("B")], Plans.Applies[0].Selected);
    }

    [Fact]
    public async Task CancellingTheReview_WritesNothing()
    {
        var cut = await OpenWith(Row("A", PlanStatus.Ready));
        OpenReview(cut);

        ClickButton(Providers, "Cancel");

        Assert.Empty(Plans.Applies);
    }

    [Fact]
    public async Task AProtectedTarget_StillNeedsTheTypedEnvironmentName()
    {
        Plans.OnCheck = (_, _) => Check(Prod, Row("A", PlanStatus.Ready));
        var cut = await OpenFileAsync();
        OpenReview(cut);
        ClickButton(Providers, "Apply");

        Providers.WaitForAssertion(() => Assert.Contains("Type <strong>prod</strong> to confirm", Providers.Markup));
        Assert.Empty(Plans.Applies);
        ClickButton(Providers, "Cancel");
        Assert.Empty(Plans.Applies);

        OpenReview(cut);
        ClickButton(Providers, "Apply");
        Providers.WaitForAssertion(() => Providers.Find("input.az-input").Input("PROD"));
        ClickButton(Providers, "Confirm");

        cut.WaitForAssertion(() => Assert.Single(Plans.Applies));
        Assert.Equal("prod", Plans.Applies[0].Options.ConfirmedEnvironment);
    }

    [Fact]
    public async Task AGlobalRow_StillNeedsTheGlobalCheckbox()
    {
        var cut = await OpenWith(Row("Log", PlanStatus.Ready) with { Scope = ConfigScope.Global });
        OpenReview(cut);

        Assert.True(ButtonOf(Providers, "Apply").HasAttribute("disabled"));
        Providers.Find(".az-apply-global input").Change(true);
        ClickButton(Providers, "Apply");

        cut.WaitForAssertion(() => Assert.Single(Plans.Applies));
        Assert.True(Plans.Applies[0].Options.ConfirmGlobal);
    }

    [Fact]
    public async Task AnExistingSecret_StillNeedsItsConfirmation_NamingVaultAndSecret()
    {
        Plans.OnCheck = (_, _) =>
        {
            var check = Check(SecretCheckRow("Api:Key", PlanStatus.Ready));
            return check with
            {
                Plan = check.Plan with { Warnings = [new SyncWarning(SyncWarningKind.SecretExists, "Api:Key", "The secret already exists.")] },
            };
        };
        var cut = await OpenFileAsync();
        OpenReview(cut);

        Assert.Contains("kv-stage.vault.azure.net/orders--Api-Key", Providers.Markup);
        Assert.True(ButtonOf(Providers, "Apply").HasAttribute("disabled"));
        Providers.Find(".az-apply-existing input").Change(true);
        ClickButton(Providers, "Apply");

        cut.WaitForAssertion(() => Assert.Single(Plans.Applies));
        Assert.True(Plans.Applies[0].Options.ConfirmExistingSecrets);
        Assert.DoesNotContain(Sentinel, Providers.Markup);
    }

    [Fact]
    public async Task ARefusedApply_WritesNothing_AndShowsTheFreshCheck()
    {
        var cut = await OpenWith(Row("A", PlanStatus.Ready));
        Plans.OnApply = _ => new PlanApplyResult(Check(Blocked("A", PlanReason.Stale, "A key of the plan changed in Azure.")), null);
        OpenReview(cut);

        ClickButton(Providers, "Apply");

        cut.WaitForAssertion(() => Assert.Contains("Nothing was written", cut.Markup));
        cut.WaitForAssertion(() => Assert.Contains("Blocked", RowOf(cut, "A").TextContent));
        Assert.True(BoxOf(cut, "A").HasAttribute("disabled"));
        Assert.Contains("Plan again", RowOf(cut, "A").TextContent);
        Assert.Empty(cut.FindAll(".az-plan-outcome"));
    }

    [Fact]
    public async Task AConflictOnOneRow_IsShownPerRow()
    {
        var cut = await OpenWith(Row("A", PlanStatus.Ready), Row("B", PlanStatus.Ready, "2"));
        var after = Check(Row("A", PlanStatus.NoChange), Blocked("B", PlanReason.Stale, "changed"));
        Plans.OnApply = _ =>
        {
            Plans.OnCheck = (_, _) => after;
            return new PlanApplyResult(after, new ApplyResult(1, ["orders:B"]));
        };
        OpenReview(cut);

        ClickButton(Providers, "Apply");

        cut.WaitForAssertion(() => Assert.Contains("Applied", RowOf(cut, "A").QuerySelector(".az-plan-outcome")!.TextContent));
        Assert.Contains("412", RowOf(cut, "B").QuerySelector(".az-plan-outcome")!.TextContent);
        Assert.Contains("1 changed in Azure meanwhile (412)", cut.Markup);
        Assert.Equal("Applied (1)", cut.FindAll(".az-plan-group h3")[^1].TextContent.Trim());
    }

    [Fact]
    public async Task AnAppliedSecret_IsShownAsApplied_NotAsBlocked_AndOffersNoPlanAgain()
    {
        var cut = await OpenWith(Row("A", PlanStatus.Ready));
        var after = Check(Blocked("A", PlanReason.Stale, "changed after the plan was made"));
        Plans.OnApply = _ =>
        {
            Plans.OnCheck = (_, _) => after;
            return new PlanApplyResult(Check(Row("A", PlanStatus.Ready)), new ApplyResult(1, []));
        };
        OpenReview(cut);

        ClickButton(Providers, "Apply");

        cut.WaitForAssertion(() => Assert.Equal(["Applied (1)"], cut.FindAll(".az-plan-group h3").Select(h => h.TextContent.Trim())));
        Assert.DoesNotContain("Plan again", RowOf(cut, "A").TextContent);
        Assert.DoesNotContain("changed after the plan", cut.Markup);
        Assert.True(BoxOf(cut, "A").HasAttribute("disabled"));
    }

    [Fact]
    public async Task AfterAnApply_TheTypedValueIsGone()
    {
        Plans.OnCheck = (_, inputs) => Check(SecretCheckRow("Api:Key", inputs?.Count > 0 ? PlanStatus.Ready : PlanStatus.RequiresInput));
        var cut = await OpenFileAsync();
        cut.Find("input[aria-label='Value of Api:Key']").Input(Sentinel);
        ButtonOf(cut, "Use value").Click();
        cut.WaitForAssertion(() => Assert.Contains("A value was given (hidden)", cut.Markup));
        OpenReview(cut);

        ClickButton(Providers, "Apply");

        cut.WaitForAssertion(() => Assert.Single(Plans.Applies));
        cut.WaitForAssertion(() => Assert.Empty(State.Inputs));
        Assert.DoesNotContain(Sentinel, cut.Markup);
        Assert.DoesNotContain(Sentinel, Providers.Markup);
    }

    [Fact]
    public async Task AStaleRow_ShowsWhatAzureHoldsNow_AndPlanAgainMakesItReadyWithoutTouchingTheFile()
    {
        var staleRow = Blocked("A", PlanReason.Stale, "A key of the plan changed in Azure.", exists: true) with { Now = new PlanExpected(true, "etag-now") };
        Plans.OnCheck = (file, _) => file.Changes[0].Expected.ETag == "etag-now" ? Check(Row("A", PlanStatus.Ready, exists: true)) : Check(staleRow);
        var cut = await OpenFileAsync();

        var row = RowOf(cut, "A");
        Assert.Contains("old", row.TextContent);
        Assert.Contains("what Azure holds now", row.TextContent);
        Assert.True(BoxOf(cut, "A").HasAttribute("disabled"));
        ClickButton(cut, "Plan again");

        cut.WaitForAssertion(() => Assert.False(BoxOf(cut, "A").HasAttribute("disabled")));
        Assert.True(BoxOf(cut, "A").HasAttribute("checked"));
        Assert.Equal("etag-now", State.File!.Changes[0].Expected.ETag);
        Assert.Empty(Loader.Loads.Skip(1)); // the file was read once; nothing is read or written again
    }

    [Fact]
    public async Task ARowBlockedByAnUnknownVault_ShowsTheVaultPicker_AndTheChosenVaultIsSaved()
    {
        Workflow.Vaults = [new AzureResource("/subscriptions/s/vaults/kv-new", "kv-new", new Uri("https://kv-new.vault.azure.net"), "s", "rg", new Dictionary<string, string>())];
        var cut = await OpenWith(Blocked("Api:Key", PlanReason.VaultUnknown, "No vault is known for stage."));

        cut.WaitForAssertion(() => cut.Find(".az-vault-item").Click());

        cut.WaitForAssertion(() => Assert.Equal([("stage", new Uri("https://kv-new.vault.azure.net"))], WorkspaceService.Vaults));
        Assert.Equal(2, Plans.Checks.Count);
    }
}
