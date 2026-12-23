using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Plans;
using AzCfg.Ui.Application.PlanReview;
using static AzCfg.Ui.Tests.Application.PlanReview.PlanFixtures;

namespace AzCfg.Ui.Tests.Application.PlanReview;

public sealed class PlanReviewSelectionTests
{
    private static ScopedKey Id(string key) => new(ConfigScope.Service, key);

    [Fact]
    public void Initial_FilePlan_SelectsEveryReadyRow_AndNothingElse()
    {
        var check = Check(Row("A", PlanStatus.Ready), Row("B", PlanStatus.Ready, exists: true), Blocked("C", PlanReason.Stale, "x"), SecretCheckRow("D"), Row("E", PlanStatus.NoChange));

        Assert.Equal([Id("A"), Id("B")], PlanReviewSelection.Initial(PlanOrigin.File, check).Order(Comparer<ScopedKey>.Create((a, b) => string.CompareOrdinal(a.Key, b.Key))));
    }

    [Fact]
    public void Initial_Transfer_SelectsMissingKeys_NotChangedOnes()
    {
        var check = Check(Row("Missing", PlanStatus.Ready), Row("Changed", PlanStatus.Ready, exists: true));

        var selected = PlanReviewSelection.Initial(PlanOrigin.Transfer, check);

        Assert.Equal([Id("Missing")], selected);
    }

    [Fact]
    public void After_KeepsTheUnselectedRowUnselected_AndSelectsARowThatTurnedReady()
    {
        var before = Check(Row("A", PlanStatus.Ready), Row("B", PlanStatus.Ready), SecretCheckRow("S"));
        var after = Check(Row("A", PlanStatus.Ready), Row("B", PlanStatus.Ready), SecretCheckRow("S", PlanStatus.Ready));

        var selected = PlanReviewSelection.After(PlanOrigin.File, before, after, new HashSet<ScopedKey> { Id("A") });

        Assert.Equal(new HashSet<ScopedKey> { Id("A"), Id("S") }, selected);
    }

    [Fact]
    public void After_TransferRowThatTurnedReadyAndExistsInTheTarget_StaysUnselected()
    {
        var before = Check(Row("C", PlanStatus.RequiresInput, exists: true));
        var after = Check(Row("C", PlanStatus.Ready, exists: true));

        Assert.Empty(PlanReviewSelection.After(PlanOrigin.Transfer, before, after, new HashSet<ScopedKey>()));
    }

    [Fact]
    public void After_DropsARowThatIsNotReadyAnyMore()
    {
        var before = Check(Row("A", PlanStatus.Ready));
        var after = Check(Blocked("A", PlanReason.Stale, "changed"));

        Assert.Empty(PlanReviewSelection.After(PlanOrigin.File, before, after, new HashSet<ScopedKey> { Id("A") }));
    }
}
