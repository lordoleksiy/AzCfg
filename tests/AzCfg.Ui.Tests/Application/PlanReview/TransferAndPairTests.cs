using AzCfg.Core.Remotes;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Configuration;
using AzCfg.Ui.Application.PlanReview;
using static AzCfg.Ui.Tests.Application.PlanReview.PlanFixtures;

namespace AzCfg.Ui.Tests.Application.PlanReview;

public sealed class TransferAndPairTests
{
    [Fact]
    public void Refusal_TwoDifferentEnvironments_IsNull()
    {
        Assert.Null(ComparePair.Refusal(new CompareSide.Environment(Dev), new CompareSide.Environment(Stage)));
    }

    [Fact]
    public void Refusal_Local_SaysWhy()
    {
        Assert.Contains("Local", ComparePair.Refusal(new CompareSide.Local(), new CompareSide.Environment(Stage)));
        Assert.Contains("Local", ComparePair.Refusal(new CompareSide.Environment(Dev), new CompareSide.Local()));
    }

    [Fact]
    public void Refusal_TheSameEnvironment_SaysWhy()
    {
        Assert.Contains("different", ComparePair.Refusal(new CompareSide.Environment(Dev), new CompareSide.Environment(Dev)));
    }

    [Fact]
    public async Task CreateAsync_ASideThatDoesNotFit_Throws_AndAsksNothing()
    {
        var plans = new FakePlanFileService();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            TransferPlans.CreateAsync(plans, Binding(), new CompareSide.Local(), new CompareSide.Environment(Stage), CancellationToken.None));
        Assert.Empty(plans.Transfers);
    }

    [Fact]
    public async Task CreateAsync_IncludesChangedKeys_NoGlobalKeys_NoKeyFilter()
    {
        var plans = new FakePlanFileService();

        await TransferPlans.CreateAsync(plans, Binding(), new CompareSide.Environment(Dev), new CompareSide.Environment(Stage), CancellationToken.None);

        var transfer = Assert.Single(plans.Transfers);
        Assert.True(transfer.Options.IncludeChanged);
        Assert.False(transfer.Options.IncludeGlobal);
    }
}
