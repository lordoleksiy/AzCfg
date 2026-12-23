using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Plans;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.PlanReview;
using static AzCfg.Ui.Tests.Application.PlanReview.PlanFixtures;

namespace AzCfg.Ui.Tests.Application.PlanReview;

public sealed class PlanReviewApplyTests
{
    private static ScopedKey Svc(string key) => new(ConfigScope.Service, key);

    [Fact]
    public void SelectedPlan_KeepsTheChangesOfTheSelectedRowsOnly_AndTheScopeMatters()
    {
        var check = Check(Row("A", PlanStatus.Ready), Row("B", PlanStatus.Ready), SecretCheckRow("Api:Key", PlanStatus.Ready));

        var plan = PlanReviewApply.SelectedPlan(check, new HashSet<ScopedKey> { Svc("B"), Svc("Api:Key") });

        Assert.Equal(["B", "Api:Key"], plan.Changes.Select(c => c.After!.Key));
        Assert.False(plan.TouchesGlobal);
        Assert.Equal(["B", "Api:Key"], PlanReviewApply.Changes(plan).Select(c => c.Key));
    }

    [Fact]
    public void SelectedPlan_AGlobalRowAndAServiceRowWithTheSameKey_AreToldApart()
    {
        var global = Row("Log", PlanStatus.Ready) with { Scope = ConfigScope.Global };
        var check = Check(Row("Log", PlanStatus.Ready), global);

        var service = PlanReviewApply.SelectedPlan(check, new HashSet<ScopedKey> { Svc("Log") });
        var both = PlanReviewApply.SelectedPlan(check, new HashSet<ScopedKey> { Svc("Log"), global.Id });

        Assert.Single(service.Changes);
        Assert.False(service.TouchesGlobal);
        Assert.Equal(2, both.Changes.Count);
        Assert.True(both.TouchesGlobal);
    }

    [Fact]
    public void Remaining_FollowsTheKeysThatStayInTheReview()
    {
        var ids = new HashSet<ScopedKey> { Svc("A"), Svc("B") };

        Assert.Equal([Svc("B")], PlanReviewApply.Remaining(ids, new HashSet<string> { "B" }));
    }

    [Fact]
    public void Blockers_ArethoseOfTheApplyGuard_SoTheProdNameAndGlobalConfirmationsStay()
    {
        var global = Row("Log", PlanStatus.Ready) with { Scope = ConfigScope.Global };
        var plan = PlanReviewApply.SelectedPlan(Check(Prod, global), new HashSet<ScopedKey> { global.Id });

        Assert.Equal([ApplyBlocker.EnvironmentNotConfirmed, ApplyBlocker.GlobalNotConfirmed], PlanReviewApply.Blockers(plan, new ApplyOptions()));
        Assert.Empty(PlanReviewApply.Blockers(plan, new ApplyOptions("prod", ConfirmGlobal: true)));
    }
}
