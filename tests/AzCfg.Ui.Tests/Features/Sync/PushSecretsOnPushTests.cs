using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using Bunit;
using static AzCfg.Ui.Tests.Features.Sync.SyncFixtures;

namespace AzCfg.Ui.Tests.Features.Sync;

/// <summary>ADR 0018 in Sync › Push: Key Vault rows, reference kinds, duplicate-key warnings and block, global deletes.</summary>
public sealed class PushSecretsOnPushTests : SyncContext
{
    private static readonly Uri SecretUri = new("https://kv.vault.azure.net/secrets/shared--api-key");

    private static Change Reference(ChangeKind kind) =>
        new(kind, kind == ChangeKind.Update ? Entry("Api:Key", "old") : null, new ConfigEntry("Api:Key", ConfigScope.Service, new ConfigValue.KeyVaultRef(SecretUri)));

    [Fact]
    public void Rows_NewSecretAndReferences_ShowKeyVaultBadgeAndKindText()
    {
        Workflow.PushPlan = (b, e) => Plan(b, e,
        [
            new Change(ChangeKind.CreateSecret, null, new ConfigEntry("Db:Password", ConfigScope.Service, new ConfigValue.KeyVaultRef(SecretUri)), "orders--Db--Password", new SecretString(Sentinel)),
            Reference(ChangeKind.Add),
            Reference(ChangeKind.Update) with { After = new ConfigEntry("Api:Other", ConfigScope.Service, new ConfigValue.KeyVaultRef(SecretUri)), Before = Entry("Api:Other", "old") },
            Add("Plain", "1"),
        ]);
        var cut = RenderSync(Seed(Binding()));

        string Kind(string key) => cut.Find($"tr[data-key=\"{key}\"] .az-sync-kind").TextContent.Trim();
        bool Badge(string key) => cut.FindAll($"tr[data-key=\"{key}\"] .az-sync-badge.keyvault").Count == 1;

        Assert.Equal("Add secret", Kind("Db:Password"));
        Assert.Equal("Add reference", Kind("Api:Key"));
        Assert.Equal("Update reference", Kind("Api:Other"));
        Assert.Equal("Add", Kind("Plain"));
        Assert.All(new[] { "Db:Password", "Api:Key", "Api:Other" }, k => Assert.True(Badge(k), k));
        Assert.False(Badge("Plain"));
        Assert.DoesNotContain(Sentinel, cut.Markup);
    }

    [Fact]
    public void Warnings_NewKinds_ShowTheirMessage()
    {
        Workflow.PushPlan = (b, e) => Plan(b, e) with
        {
            Warnings =
            [
                new SyncWarning(SyncWarningKind.SecretKeyStoredPlain, "Db:Password", "Stored as plain text; use a Key Vault reference."),
                new SyncWarning(SyncWarningKind.DuplicateLocalKey, "A", "'A' is in both local files."),
            ],
        };
        var cut = RenderSync(Seed(Binding()));

        Assert.Contains("Stored as plain text; use a Key Vault reference.", cut.Markup);
        Assert.Contains("'A' is in both local files.", cut.Markup);
    }

    [Fact]
    public void DuplicateLocalKey_Blocker_ExplainsWhyApplyIsDisabled()
    {
        Workflow.PushPlan = (b, e) => Plan(b, e, [Add("A", "1")]) with
        {
            Warnings = [new SyncWarning(SyncWarningKind.DuplicateLocalKey, "A", "'A' is in both local files.")],
        };
        var cut = RenderSync(Seed(Binding()));

        var apply = ButtonStartingWith(cut, "Apply");
        Assert.True(apply.HasAttribute("disabled"));
        Assert.Contains("both local files", apply.GetAttribute("title"));
    }

    [Fact]
    public void DuplicateLocalKey_ResolveDuplicate_OpensTheKeyInBrowse()
    {
        Workflow.PushPlan = (b, e) => Plan(b, e, [Add("A", "1")]) with
        {
            Warnings = [new SyncWarning(SyncWarningKind.DuplicateLocalKey, "A", "'A' is in both local files.")],
        };
        var session = Seed(Binding());
        var cut = RenderSync(session);

        cut.FindAll("fluent-button").First(b => b.TextContent.Trim() == "Resolve duplicate").Click();

        Assert.Equal("A", session.SelectedKey);
        Assert.Equal(AzCfg.Ui.Application.State.ProjectMode.Browse, session.Mode);
    }

    [Fact]
    public void OtherWarnings_HaveNoResolveDuplicateAction()
    {
        Workflow.PushPlan = (b, e) => Plan(b, e) with
        {
            Warnings = [new SyncWarning(SyncWarningKind.SecretKeyStoredPlain, "Db:Password", "Stored as plain text.")],
        };
        var cut = RenderSync(Seed(Binding()));

        Assert.DoesNotContain(cut.FindAll("fluent-button"), b => b.TextContent.Trim() == "Resolve duplicate");
    }

    [Fact]
    public void GlobalDelete_Checked_PlansAgainWithTheGlobalKey()
    {
        var skipped = new SyncWarning(SyncWarningKind.DeleteSkipped, "Log:Level", "'Log:Level' is a global key; it is deleted only when selected explicitly (--delete --key global:Log:Level).");
        Workflow.GlobalDeletePlan = (b, e, keys) => keys.Count == 0
            ? Plan(b, e, [Add("A", "1")]) with { Warnings = [skipped] }
            : Plan(b, e, [Add("A", "1"), new Change(ChangeKind.Delete, Entry("Log:Level", "Info", ConfigScope.Global), null)]) with { TouchesGlobal = true };
        var cut = RenderSync(Seed(Binding()));

        Assert.Empty(cut.FindAll("[data-global-delete]"));
        cut.Find("input.az-sync-deletes").Change(true);
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll("[data-global-delete=\"Log:Level\"]")));
        Assert.Empty(Workflow.DeletedGlobal[^1]);

        cut.Find("input[aria-label='Delete global key Log:Level']").Change(true);

        cut.WaitForAssertion(() => Assert.Equal(["Log:Level"], Workflow.DeletedGlobal[^1]));
        cut.WaitForAssertion(() => Assert.Contains("touches global", cut.Markup));
        Assert.True(cut.Find("input[aria-label='Delete global key Log:Level']").HasAttribute("checked"));
        Assert.Contains("Delete", cut.Find("tr[data-key=\"Log:Level\"] .az-sync-kind").TextContent);

        cut.Find("input[aria-label='Delete global key Log:Level']").Change(false);
        cut.WaitForAssertion(() => Assert.Empty(Workflow.DeletedGlobal[^1]));
    }
}
