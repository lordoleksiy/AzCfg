using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Plans;
using AzCfg.Ui.Application.PlanReview;
using AzCfg.Ui.Application.State;
using static AzCfg.Ui.Tests.Application.PlanReview.PlanFixtures;

namespace AzCfg.Ui.Tests.Application.PlanReview;

public sealed class PlanReviewsTests
{
    private static readonly ScopedKey S = new(ConfigScope.Service, "Api:Key");

    private readonly TabsState _tabs = new();

    [Fact]
    public void ClosingTheTab_DropsTheStateAndItsTypedValues()
    {
        using var reviews = new PlanReviews(_tabs);
        var state = PlanReviewState.FromFile("file:x", "Review plan", "x.json", Binding(), File());
        reviews.Add(state);
        _tabs.Open(new TabDescriptor(TabKind.PlanReview, PlanId: "file:x"), "Review plan");
        state.SetInput(S, new PlanInput.Value(new SecretString(Sentinel)));

        _tabs.ForceClose(_tabs.Tabs.Single().Id);

        Assert.Null(reviews.Find("file:x"));
        Assert.Empty(state.Inputs);
    }

    [Fact]
    public void AStateWhoseTabIsNotOpenYet_IsKept()
    {
        using var reviews = new PlanReviews(_tabs);
        reviews.Add(PlanReviewState.FromFile("file:x", "Review plan", "x.json", Binding(), File()));

        _tabs.Open(new TabDescriptor(TabKind.Welcome), "Welcome");

        Assert.NotNull(reviews.Find("file:x"));
    }

    [Fact]
    public void ADifferentTabClosing_KeepsTheOtherState()
    {
        using var reviews = new PlanReviews(_tabs);
        reviews.Add(PlanReviewState.FromFile("file:x", "Review plan", "x.json", Binding(), File()));
        _tabs.Open(new TabDescriptor(TabKind.PlanReview, PlanId: "file:x"), "Review plan");
        var welcome = _tabs.Open(new TabDescriptor(TabKind.Welcome), "Welcome");

        _tabs.ForceClose(welcome);

        Assert.NotNull(reviews.Find("file:x"));
    }

    [Fact]
    public void Dispose_ClearsEveryInput()
    {
        var reviews = new PlanReviews(_tabs);
        var state = PlanReviewState.FromFile("file:x", "Review plan", "x.json", Binding(), File());
        reviews.Add(state);
        state.SetInput(S, new PlanInput.Link("x"));

        reviews.Dispose();

        Assert.Empty(state.Inputs);
        Assert.Null(reviews.Find("file:x"));
    }
}
