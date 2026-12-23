using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Plans;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.PlanReview;
using AzCfg.Ui.Application.Security;
using static AzCfg.Ui.Tests.Application.PlanReview.PlanFixtures;

namespace AzCfg.Ui.Tests.Application.PlanReview;

public sealed class PlanReviewRowsTests
{
    [Fact]
    public void Group_OrdersNeedsInputBlockedReadyNoChange_AndDropsEmptyGroups()
    {
        var check = Check(Row("A", PlanStatus.NoChange), Row("B", PlanStatus.Ready), Blocked("C", PlanReason.Stale, "changed"), SecretCheckRow("D"), Row("E", PlanStatus.Ready));

        var groups = PlanReviewRows.Group(check);

        Assert.Equal([PlanStatus.RequiresInput, PlanStatus.Blocked, PlanStatus.Ready, PlanStatus.NoChange], groups.Select(g => g.Status));
        Assert.Equal(["Needs input", "Blocked", "Ready", "No change"], groups.Select(g => g.Title));
        Assert.Equal(["B", "E"], groups[2].Rows.Select(r => r.Key));
        Assert.Single(PlanReviewRows.Group(Check(Row("A", PlanStatus.Ready))));
    }

    [Fact]
    public void Row_PlainKey_ShowsCurrentAndNewValue()
    {
        var row = PlanReviewRows.Row(Row("Db:Host", PlanStatus.Ready, "new", exists: true));

        Assert.Equal("old", row.CurrentText);
        Assert.Equal("new", row.NewText);
        Assert.Equal("Set", row.OperationText);
        Assert.True(row.Selectable);
    }

    [Fact]
    public void Row_AbsentKey_SaysNotSet()
    {
        Assert.Equal("(not set)", PlanReviewRows.Row(Row("A", PlanStatus.Ready)).CurrentText);
    }

    [Fact]
    public void Row_DeleteHasNoNewValue_AndSensitiveRowsAreMasked()
    {
        var delete = PlanReviewRows.Row(Row("A", PlanStatus.Ready, exists: true) with { Operation = PlanOperation.Delete, Value = null });
        var secret = PlanReviewRows.Row(SecretCheckRow("Api:Key", PlanStatus.Ready) with { Value = Sentinel, Current = new ComparisonValue(false, Sentinel) });

        Assert.Equal("(deleted)", delete.NewText);
        Assert.Equal(SecretPolicy.Mask, secret.NewText);
        Assert.Equal(SecretPolicy.Mask, secret.CurrentText);
        Assert.DoesNotContain(Sentinel, secret.ToString());
    }

    [Fact]
    public void Row_SecretLine_NamesSecretAndVaultWithTheAction()
    {
        var create = PlanReviewRows.Row(SecretCheckRow("Api:Key"));
        var link = PlanReviewRows.Row(SecretCheckRow("Api:Key") with { Operation = PlanOperation.Reference, SecretAction = AzCfg.Core.Sync.SecretAction.LinkExisting });
        var version = PlanReviewRows.Row(SecretCheckRow("Api:Key") with { SecretAction = AzCfg.Core.Sync.SecretAction.NewVersion });

        Assert.Equal("Create secret orders--Api-Key in kv-stage.vault.azure.net", create.SecretLine);
        Assert.Equal("Link to existing secret orders--Api-Key in kv-stage.vault.azure.net", link.SecretLine);
        Assert.StartsWith("New version of orders--Api-Key", version.SecretLine);
        Assert.Equal("Set secret", create.OperationText);
        Assert.Equal("Link secret", link.OperationText);
    }

    [Fact]
    public void Row_NotReadyRows_CannotBeSelected_AndStaleAndVaultFlagsFollowTheReason()
    {
        var stale = PlanReviewRows.Row(Blocked("A", PlanReason.Stale, "changed"));
        var vault = PlanReviewRows.Row(Blocked("B", PlanReason.VaultUnknown, "no vault"));
        var input = PlanReviewRows.Row(SecretCheckRow("C"));
        var unchanged = PlanReviewRows.Row(Row("D", PlanStatus.NoChange));

        Assert.All(new[] { stale, vault, input, unchanged }, r => Assert.False(r.Selectable));
        Assert.True(stale.IsStale);
        Assert.False(vault.IsStale);
        Assert.True(vault.NeedsVault);
        Assert.True(input.NeedsInput);
        Assert.Equal("changed", stale.Message);
    }

    [Fact]
    public void Age_SaysHowLongAgo()
    {
        var now = Made.AddMinutes(12);

        Assert.Equal("12 minutes ago", PlanReviewText.Age(Made, now));
        Assert.Equal("1 hour ago", PlanReviewText.Age(Made, Made.AddMinutes(61)));
        Assert.Equal("2 days ago", PlanReviewText.Age(Made, Made.AddDays(2)));
        Assert.Equal("just now", PlanReviewText.Age(Made, Made));
        Assert.Equal("just now", PlanReviewText.Age(Made, Made.AddMinutes(-5)));
    }
}
