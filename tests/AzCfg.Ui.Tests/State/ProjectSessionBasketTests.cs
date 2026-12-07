using AzCfg.Ui.Application.State;

namespace AzCfg.Ui.Tests.State;

/// <summary>ADR 0021 D3: the basket per environment and lane lives in the session and survives mode, environment and invalidation.</summary>
public sealed class ProjectSessionBasketTests
{
    [Fact]
    public void BasketFor_Unknown_IsEmpty()
    {
        var session = new ProjectSession("p");

        Assert.True(session.BasketFor("dev", SyncLane.Push).IsEmpty);
        Assert.Equal(0, session.BasketCount);
    }

    [Fact]
    public void AddToBasket_PerEnvironmentIgnoringCaseAndPerLane()
    {
        var session = new ProjectSession("p");

        session.AddToBasket("dev", SyncLane.Push, ["A", "B"]);
        session.AddToBasket("DEV", SyncLane.Pull, ["C"]);

        Assert.Equal(["A", "B"], session.BasketFor("Dev", SyncLane.Push).Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["C"], session.BasketFor("dev", SyncLane.Pull).Keys);
        Assert.True(session.BasketFor("stage", SyncLane.Push).IsEmpty);
        Assert.Equal(3, session.BasketCount);
    }

    [Fact]
    public void AddToBasket_RaisesChanged()
    {
        var session = new ProjectSession("p");
        var changed = 0;
        session.Changed += () => changed++;

        session.AddToBasket("dev", SyncLane.Edits, ["A"]);

        Assert.Equal(1, changed);
    }

    [Fact]
    public void RemoveFromBasket_LastKey_LeavesAnEmptyBasket()
    {
        var session = new ProjectSession("p");
        session.AddToBasket("dev", SyncLane.Push, ["A"]);

        session.RemoveFromBasket("dev", SyncLane.Push, ["A"]);

        Assert.True(session.BasketFor("dev", SyncLane.Push).IsEmpty);
        Assert.Equal(0, session.BasketCount);
    }

    [Fact]
    public void CompleteBasket_AppliedLeave_FailedStayMarked()
    {
        var session = new ProjectSession("p");
        session.AddToBasket("dev", SyncLane.Push, ["A", "B"]);

        session.CompleteBasket("dev", SyncLane.Push, applied: ["A"], failed: ["B"]);

        var basket = session.BasketFor("dev", SyncLane.Push);
        Assert.Equal(["B"], basket.Keys);
        Assert.Equal(["B"], basket.Failed);
    }

    [Fact]
    public void LanesOf_KeyInTwoLanesOfOneEnvironment()
    {
        var session = new ProjectSession("p");
        session.AddToBasket("dev", SyncLane.Push, ["A"]);
        session.AddToBasket("dev", SyncLane.Edits, ["A"]);
        session.AddToBasket("stage", SyncLane.Pull, ["A"]);

        Assert.Equal([SyncLane.Push, SyncLane.Edits], session.LanesOf("dev", "A"));
        Assert.Empty(session.LanesOf("dev", "a"));
    }

    [Theory]
    [InlineData(InvalidationCause.LocalWrite)]
    [InlineData(InvalidationCause.RemoteWrite)]
    [InlineData(InvalidationCause.Binding)]
    [InlineData(InvalidationCause.Refresh)]
    public void Basket_SurvivesInvalidateModeAndEnvironmentChange(InvalidationCause cause)
    {
        var session = new ProjectSession("p");
        session.SetEnvironment("dev");
        session.AddToBasket("dev", SyncLane.Push, ["A"]);

        session.Invalidate(cause);
        session.SetMode(ProjectMode.Sync);
        session.SetEnvironment("stage");
        session.SetEnvironment("dev");

        Assert.Equal(["A"], session.BasketFor("dev", SyncLane.Push).Keys);
    }
}
