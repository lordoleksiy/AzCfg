using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Plans;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.PlanReview;
using AzCfg.Ui.Application.State;
using Bunit;
using static AzCfg.Ui.Tests.Application.PlanReview.PlanFixtures;

namespace AzCfg.Ui.Tests.Features.PlanReview;

public sealed class PlanReviewTabTests : PlanReviewContext
{
    private static ScopedKey Svc(string key) => new(ConfigScope.Service, key);

    [Fact]
    public async Task Header_ShowsServiceDirectionAgeAndFileName()
    {
        Plans.OnCheck = (_, _) => Check(Row("A", PlanStatus.Ready));

        var cut = await OpenFileAsync("C:/plans/orders.plan.json");

        var head = cut.Find(".az-plan-head").TextContent;
        Assert.Contains("Review plan", head);
        Assert.Contains("orders", head);
        Assert.Contains("dev → stage", head);
        Assert.Contains("12 minutes ago", head);
        Assert.Contains("orders.plan.json", head);
    }

    [Fact]
    public async Task Rows_AreGroupedNeedsInputThenBlockedThenReadyThenNoChange()
    {
        Plans.OnCheck = (_, _) => Check(Row("N", PlanStatus.NoChange), Row("R", PlanStatus.Ready), Blocked("B", PlanReason.SecretNotFound, "The secret is missing."), SecretCheckRow("S"));

        var cut = await OpenFileAsync();

        Assert.Equal(["Needs input (1)", "Blocked (1)", "Ready (1)", "No change (1)"], cut.FindAll(".az-plan-group h3").Select(h => h.TextContent.Trim()));
    }

    [Fact]
    public async Task ReadyRowsAreSelected_NotReadyRowsAreDisabledAndSayWhy()
    {
        Plans.OnCheck = (_, _) => Check(Row("R", PlanStatus.Ready), Blocked("B", PlanReason.SecretNotFound, "The secret to link does not exist."), SecretCheckRow("S"), Row("N", PlanStatus.NoChange));

        var cut = await OpenFileAsync();

        Assert.True(BoxOf(cut, "R").HasAttribute("checked"));
        Assert.False(BoxOf(cut, "R").HasAttribute("disabled"));
        foreach (var key in new[] { "B", "S", "N" })
        {
            Assert.True(BoxOf(cut, key).HasAttribute("disabled"), key);
            Assert.False(BoxOf(cut, key).HasAttribute("checked"), key);
        }

        Assert.Contains("The secret to link does not exist.", RowOf(cut, "B").TextContent);
        Assert.Contains("Blocked", RowOf(cut, "B").TextContent);
        Assert.Equal("The secret to link does not exist.", BoxOf(cut, "B").GetAttribute("title"));
        Assert.Contains("1 of 1 ready row selected", cut.Find(".az-plan-summary").TextContent);
    }

    [Fact]
    public async Task EachRow_ShowsKeyScopeOperationAndCurrentToNewValue()
    {
        Plans.OnCheck = (_, _) => Check(
            Row("Db:Host", PlanStatus.Ready, "new-host", exists: true),
            SecretCheckRow("Api:Key", PlanStatus.Ready) with { SecretAction = SecretAction.NewVersion },
            Row("Log", PlanStatus.Ready) with { Scope = ConfigScope.Global });

        var cut = await OpenFileAsync();

        var host = RowOf(cut, "Db:Host").TextContent;
        Assert.Contains("service", host);
        Assert.Contains("old", host);
        Assert.Contains("new-host", host);
        Assert.Contains("New version of orders--Api-Key in kv-stage.vault.azure.net", RowOf(cut, "Api:Key").TextContent);
        Assert.Contains("global", RowOf(cut, "Log").TextContent);
    }

    [Fact]
    public async Task SelectingAndUnselecting_UpdatesTheApplyButton()
    {
        Plans.OnCheck = (_, _) => Check(Row("A", PlanStatus.Ready), Row("B", PlanStatus.Ready));
        var cut = await OpenFileAsync();
        Assert.Contains("Review and apply (2)", cut.Markup);

        BoxOf(cut, "A").Change(false);

        Assert.Contains("Review and apply (1)", cut.Markup);
        Assert.Equal([Svc("B")], State.Selected);
        cut.Find(".az-plan-all input").Change(false);
        Assert.True(ButtonOf(cut, "Review and apply").HasAttribute("disabled"));
    }

    [Fact]
    public async Task ABadFile_ShowsTheErrorAndNoRows()
    {
        Load = PlanFileLoad.Failed("This is not a usable plan file: Unknown property 'changes[0].color'.");

        var cut = await OpenFileAsync();

        Assert.Contains("Unknown property 'changes[0].color'", cut.Find("[role=alert]").TextContent);
        Assert.Empty(cut.FindAll("table"));
        Assert.Empty(Plans.Checks);
    }

    [Fact]
    public async Task ACheckThatFails_ShowsTheMessage_AndRetries()
    {
        Plans.OnCheck = (_, _) => throw new PlanFileException("x");
        var cut = await OpenFileAsync();
        Assert.Contains("PlanFileException", cut.Markup);
        Plans.OnCheck = (_, _) => Check(Row("A", PlanStatus.Ready));

        cut.FindAll("fluent-button").First(b => b.TextContent.Trim() == "Retry").Click();

        cut.WaitForAssertion(() => Assert.NotNull(RowOf(cut, "A")));
    }

    [Fact]
    public async Task ATransfer_PreselectsMissingKeys_NotChangedOnes_AndNeverShowsDelete()
    {
        Plans.Transfer = File(SetRow("Missing"), SetRow("Changed"));
        Plans.OnCheck = (_, _) => Check(Row("Missing", PlanStatus.Ready), Row("Changed", PlanStatus.Ready, exists: true));
        await Service.OpenTransferAsync(Binding(), new CompareSide.Environment(Dev), new CompareSide.Environment(Stage), CancellationToken.None);

        var cut = RenderTab();

        Assert.True(BoxOf(cut, "Missing").HasAttribute("checked"));
        Assert.False(BoxOf(cut, "Changed").HasAttribute("checked"));
        Assert.False(BoxOf(cut, "Changed").HasAttribute("disabled"));
        Assert.Contains("Review and apply (1)", cut.Markup);
        Assert.Contains("Transfer dev → stage", cut.Find(".az-plan-head").TextContent);
        Assert.DoesNotContain("Delete", cut.Markup);
    }

    [Fact]
    public void ATabThatHasNoState_SaysSo()
    {
        Tabs.Open(new TabDescriptor(TabKind.PlanReview, PlanId: "file:gone"), "Review plan");

        var cut = RenderTab();

        Assert.Contains("no longer open", cut.Markup);
    }
}
