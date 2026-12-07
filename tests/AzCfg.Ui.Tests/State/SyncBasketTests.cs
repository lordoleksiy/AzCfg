using AzCfg.Ui.Application.State;

namespace AzCfg.Ui.Tests.State;

/// <summary>ADR 0021 D3: the basket holds keys only (ordinal), failures stay marked after apply.</summary>
public sealed class SyncBasketTests
{
    [Fact]
    public void Empty_HasNoKeys()
    {
        Assert.True(SyncBasket.Empty.IsEmpty);
        Assert.Empty(SyncBasket.Empty.Keys);
        Assert.Empty(SyncBasket.Empty.Failed);
    }

    [Fact]
    public void Add_KeepsKeysOrdinalAndDistinct()
    {
        var basket = SyncBasket.Empty.Add(["Db:Host", "db:host", "Db:Host"]);

        Assert.Equal(["Db:Host", "db:host"], basket.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Add_IsImmutable()
    {
        var basket = SyncBasket.Empty.Add(["A"]);

        _ = basket.Add(["B"]);

        Assert.Equal(["A"], basket.Keys);
    }

    [Fact]
    public void Remove_DropsKeysAndTheirFailureMarks()
    {
        var basket = SyncBasket.Empty.Add(["A", "B"]).AfterApply(applied: [], failed: ["A"]);

        var after = basket.Remove(["A"]);

        Assert.Equal(["B"], after.Keys);
        Assert.Empty(after.Failed);
    }

    [Fact]
    public void AfterApply_AppliedLeave_FailedStayMarked_OthersStay()
    {
        var basket = SyncBasket.Empty.Add(["A", "B", "C"]);

        var after = basket.AfterApply(applied: ["A"], failed: ["B"]);

        Assert.Equal(["B", "C"], after.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["B"], after.Failed);
    }

    [Fact]
    public void AfterApply_FailedKeyNotInBasket_IsNotAdded()
    {
        var after = SyncBasket.Empty.Add(["A"]).AfterApply(applied: [], failed: ["Z"]);

        Assert.Equal(["A"], after.Keys);
        Assert.Empty(after.Failed);
    }

    [Fact]
    public void Add_ExistingFailedKey_ClearsItsMark()
    {
        var basket = SyncBasket.Empty.Add(["A"]).AfterApply(applied: [], failed: ["A"]);

        Assert.Empty(basket.Add(["A"]).Failed);
    }
}
