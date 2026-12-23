using AzCfg.Core.Model;
using AzCfg.Core.Remotes;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Shared;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using static AzCfg.Ui.Tests.Features.Sync.SyncFixtures;

namespace AzCfg.Ui.Tests.Features.Sync;

/// <summary>ADR 0021 D3: a non-empty basket preselects only its keys; the rest is counted outside; apply empties it, a 412 key stays marked.</summary>
public sealed class PushBasketTests : SyncContext
{
    private static AngleSharp.Dom.IElement Apply(IRenderedComponent<AzCfg.Ui.Features.Sync.SyncMode> cut) => ButtonStartingWith(cut, "Apply");

    private void FourChanges() => Workflow.PushPlan = (b, e) => Plan(b, e, [Add("A", "1"), Add("B", "2"), Add("C", "3"), Add("D", "4")]);

    [Fact]
    public void EmptyBasket_EveryChangeSelected_NoBasketBar()
    {
        FourChanges();
        var cut = RenderSync(Seed(Binding()));

        Assert.Contains("4 of 4 changes", cut.Markup);
        Assert.Empty(cut.FindAll(".az-sync-basket"));
    }

    [Fact]
    public void Basket_PreselectsOnlyItsKeys_CountsTheRestOutside_ListsStale()
    {
        FourChanges();
        var session = Seed(Binding());
        session.AddToBasket("dev", SyncLane.Push, ["A", "B", "C", "Gone"]);

        var cut = RenderSync(session);

        Assert.Equal(["A", "B", "C"], Workflow.Selections[^1]);
        Assert.Contains("1 more change outside the basket", cut.Markup);
        Assert.NotNull(cut.Find("[data-stale='Gone']"));
    }

    [Fact]
    public void AddOutside_JoinsTheBasketAndTheSelection()
    {
        FourChanges();
        var session = Seed(Binding());
        session.AddToBasket("dev", SyncLane.Push, ["A"]);
        var cut = RenderSync(session);

        Click(cut, "Add");

        Assert.Equal(["A", "B", "C", "D"], session.BasketFor("dev", SyncLane.Push).Keys.Order());
        Assert.Contains("4 of 4 changes", cut.Markup);
    }

    [Fact]
    public void RemoveFromBasket_DeselectsWithoutAnyWrite()
    {
        FourChanges();
        var session = Seed(Binding());
        session.AddToBasket("dev", SyncLane.Push, ["A", "B"]);
        var cut = RenderSync(session);

        cut.Find("tr[data-key='A'] fluent-button[title^='Remove from the basket']").Click();

        Assert.Equal(["B"], session.BasketFor("dev", SyncLane.Push).Keys);
        Assert.Equal(["B"], Workflow.Selections[^1]);
        Assert.Empty(Workflow.Applied);
        Assert.Empty(Workflow.PulledSelected);
    }

    [Fact]
    public void Apply_AppliedKeysLeave_FailedKeyStaysMarked()
    {
        FourChanges();
        Workflow.ApplyResult = new ApplyResult(2, ["orders:B"]);
        var session = Seed(Binding());
        session.AddToBasket("dev", SyncLane.Push, ["A", "B", "C"]);
        var providers = Providers;
        var cut = RenderSync(session);

        Apply(cut).Click();
        Click(providers, "Apply");

        cut.WaitForAssertion(() => Assert.Equal(["B"], session.BasketFor("dev", SyncLane.Push).Keys));
        Assert.Equal(["B"], session.BasketFor("dev", SyncLane.Push).Failed);
    }

    [Fact]
    public void Apply_FailedGlobalKey_StaysMarkedByItsPath()
    {
        Workflow.PushPlan = (b, e) => Plan(b, e, [Add("Payments:Timeout", "1", ConfigScope.Global), Add("Payments:Url", "2")]);
        Workflow.ApplyResult = new ApplyResult(1, ["global:Payments:Timeout"]);
        var session = Seed(Binding());
        session.AddToBasket("dev", SyncLane.Push, ["Payments:Timeout", "Payments:Url"]);
        var providers = Providers;
        var cut = RenderSync(session);

        Apply(cut).Click();
        providers.WaitForAssertion(() => providers.Find("input[type=checkbox]").Change(true));
        Click(providers, "Apply");

        cut.WaitForAssertion(() => Assert.Equal(["Payments:Timeout"], session.BasketFor("dev", SyncLane.Push).Keys));
        Assert.Equal(["Payments:Timeout"], session.BasketFor("dev", SyncLane.Push).Failed);
    }

    /// <summary>App Settings are replaced as a whole: one conflict means nothing was written, and the keys are reported without a scope.</summary>
    [Fact]
    public void Apply_AppServiceConflict_NothingLeaves_FailedKeyIsMarked()
    {
        var remote = new BoundRemote("func", RemoteResolver.ParseLocation("/subscriptions/s/resourceGroups/rg/providers/Microsoft.Web/sites/app"));
        Workflow.PushPlan = (b, e) => Plan(b, e with { Remote = remote }, [Add("A", "1"), Add("B", "2")]);
        Workflow.ApplyResult = new ApplyResult(0, ["B"]);
        var session = Seed(Binding());
        session.AddToBasket("dev", SyncLane.Push, ["A", "B"]);
        var providers = Providers;
        var cut = RenderSync(session);

        Apply(cut).Click();
        Click(providers, "Apply");

        cut.WaitForAssertion(() => Assert.Equal(["B"], session.BasketFor("dev", SyncLane.Push).Failed));
        Assert.Equal(["A", "B"], session.BasketFor("dev", SyncLane.Push).Keys.Order());
    }

    [Fact]
    public void KeyInTwoLanes_ShowsTheWarning()
    {
        FourChanges();
        var session = Seed(Binding());
        session.AddToBasket("dev", SyncLane.Push, ["A"]);
        session.AddToBasket("dev", SyncLane.Pull, ["A"]);

        var cut = RenderSync(session);

        Assert.Contains("2 lanes", cut.Find("tr[data-key='A']").TextContent);
    }

    [Fact]
    public async Task BasketFlow_PushOnlyForTheActiveEnvironment_EditsForAny()
    {
        var session = Seed(Binding("dev"));
        var flow = Services.GetRequiredService<IBasketFlow>();

        Assert.True(await flow.AddAsync(ProjectId, "dev", SyncLane.Push, ["A"]));
        Assert.False(await flow.AddAsync(ProjectId, "prod", SyncLane.Push, ["A"]));
        Assert.True(await flow.AddAsync(ProjectId, "prod", SyncLane.Edits, ["B"]));

        Assert.Equal(["A"], session.BasketFor("dev", SyncLane.Push).Keys);
        Assert.True(session.BasketFor("prod", SyncLane.Push).IsEmpty);
        Assert.Equal(["B"], session.BasketFor("prod", SyncLane.Edits).Keys);
    }

    [Fact]
    public void Discard_LocalChange_PullsTheKeyAndRemovesItFromTheBasket()
    {
        FourChanges();
        var session = Seed(Binding());
        session.AddToBasket("dev", SyncLane.Push, ["A"]);
        var cut = RenderSync(session);

        cut.Find("tr[data-key='A'] fluent-button[title^='Undo this change']").Click();

        cut.WaitForAssertion(() => Assert.Equal(["A"], Assert.Single(Workflow.PulledSelected)));
        Assert.True(session.BasketFor("dev", SyncLane.Push).IsEmpty);
    }

    [Fact]
    public void PullView_Basket_PreselectsOnlyItsKeys_AndPulledKeysLeave()
    {
        Workflow.PullPreview = Pull(Binding(), Dev);
        var session = Seed(Binding(), view: SyncView.Pull);
        session.AddToBasket("dev", SyncLane.Pull, ["B"]);
        var cut = RenderSync(session);

        Assert.Contains("1 of 3 incoming", cut.Markup);
        Click(cut, "Pull selected");

        cut.WaitForAssertion(() => Assert.Equal(["B"], Assert.Single(Workflow.PulledSelected)));
        cut.WaitForAssertion(() => Assert.True(session.BasketFor("dev", SyncLane.Pull).IsEmpty));
    }
}
