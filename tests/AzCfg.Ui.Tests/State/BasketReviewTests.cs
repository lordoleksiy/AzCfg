using AzCfg.Ui.Application.State;

namespace AzCfg.Ui.Tests.State;

/// <summary>ADR 0021 D3: review re-plans and intersects with the basket; an empty basket keeps the 1.3.0 behaviour.</summary>
public sealed class BasketReviewTests
{
    [Fact]
    public void EmptyBasket_PreselectsEveryChange_NothingOutside()
    {
        var review = BasketReview.From(["A", "B"], SyncBasket.Empty);

        Assert.False(review.UsesBasket);
        Assert.Equal(["A", "B"], review.Preselected.Order());
        Assert.Empty(review.Outside);
        Assert.Empty(review.Stale);
    }

    [Fact]
    public void Basket_PreselectsOnlyItsKeys_CountsOutside_ListsStale()
    {
        var basket = SyncBasket.Empty.Add(["A", "Gone"]);

        var review = BasketReview.From(["A", "B", "C"], basket);

        Assert.True(review.UsesBasket);
        Assert.Equal(["A"], review.Preselected);
        Assert.Equal(["B", "C"], review.Outside);
        Assert.Equal(["Gone"], review.Stale);
    }

    [Fact]
    public void KeysCompareOrdinal()
    {
        var review = BasketReview.From(["a"], SyncBasket.Empty.Add(["A"]));

        Assert.Empty(review.Preselected);
        Assert.Equal(["a"], review.Outside);
        Assert.Equal(["A"], review.Stale);
    }
}
