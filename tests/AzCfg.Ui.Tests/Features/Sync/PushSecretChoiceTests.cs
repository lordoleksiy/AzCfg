using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Application.Sync;
using Bunit;
using static AzCfg.Ui.Tests.Features.Sync.SyncFixtures;

namespace AzCfg.Ui.Tests.Features.Sync;

/// <summary>S13-5: a new secret of the push review can be linked to an existing secret (or created) instead; draft rows can only link.</summary>
public sealed class PushSecretChoiceTests : SyncContext
{
    private static readonly Uri OwnUri = new("https://kv.vault.azure.net/secrets/orders--Api--Key");
    private static readonly Uri SharedUri = new("https://kv.vault.azure.net/secrets/shared--key");

    private static ProjectBinding WithVault() => Binding() with { VaultByEnvironment = new Dictionary<string, Uri> { ["dev"] = new("https://kv.vault.azure.net") } };

    private static Change NewSecret() =>
        new(ChangeKind.CreateSecret, null, new ConfigEntry("Api:Key", ConfigScope.Service, new ConfigValue.KeyVaultRef(OwnUri)), "orders--Api--Key", new SecretString(Sentinel))
        {
            SecretAction = SecretAction.NewSecret,
            Vault = "kv.vault.azure.net",
        };

    private static Change AutoLinked() =>
        new(ChangeKind.Add, null, new ConfigEntry("Api:Key", ConfigScope.Service, new ConfigValue.KeyVaultRef(SharedUri)), "shared--key")
        {
            SecretAction = SecretAction.LinkExisting,
            Vault = "kv.vault.azure.net",
        };

    private static AngleSharp.Dom.IElement Link(IRenderedComponent<AzCfg.Ui.Features.Sync.SyncMode> cut) =>
        cut.FindAll("fluent-button").First(b => b.TextContent.Trim() == "Link to existing");

    public PushSecretChoiceTests()
    {
        SecretNames.Names.AddRange([new SecretNameInfo("shared--key", true), new SecretNameInfo("old--disabled", false), new SecretNameInfo("orders--db", true)]);
    }

    [Fact]
    public void LinkExisting_OffersTheEnabledSecretsOfTheVault_AndReplansWithTheChoice()
    {
        Workflow.PushPlan = (b, _) => Plan(b, Dev, [NewSecret()]);
        Workflow.SecretChoicePlan = (b, e, choices) => choices.Any(c => c.LinkTo is not null) ? Plan(b, e, [AutoLinked()]) : Plan(b, e, [NewSecret()]);
        var cut = RenderSync(Seed(WithVault()));

        Link(cut).Click();

        cut.WaitForAssertion(() => Assert.Equal(["shared--key", "orders--db"], cut.FindAll("datalist#az-link-secret-names option").Select(o => o.GetAttribute("value") ?? string.Empty).ToArray()));
        Assert.DoesNotContain("old--disabled", cut.Markup);
        cut.Find("input[aria-label='Secret name']").Input("shared--key");
        Click(cut, "Link secret");

        cut.WaitForAssertion(() => Assert.Equal([new SecretChoice("Api:Key", ConfigScope.Service, "shared--key")], Workflow.SecretChoices[^1]));
        cut.WaitForAssertion(() => Assert.Contains("Link to existing secret", cut.Markup));
        Assert.DoesNotContain(Sentinel, cut.Markup);
        Assert.Empty(cut.FindAll("[role='group'][aria-label='Link existing secret']"));
    }

    [Fact]
    public void LinkExisting_VaultCannotBeListed_ShowsWhyAndStillAllowsTypingAName()
    {
        SecretNames.Failure = new InvalidOperationException("403 forbidden");
        Workflow.PushPlan = (b, _) => Plan(b, Dev, [NewSecret()]);
        var cut = RenderSync(Seed(WithVault()));

        Link(cut).Click();

        cut.WaitForAssertion(() => Assert.Contains("Could not list secrets", cut.Find(".az-secret-picker-error").TextContent));
        cut.Find("input[aria-label='Secret name']").Input("typed--name");
        Click(cut, "Link secret");
        cut.WaitForAssertion(() => Assert.Equal("typed--name", Workflow.SecretChoices[^1].Single().LinkTo));
    }

    [Fact]
    public void AutoLinkedRow_CanSwitchToCreateNew_WhichSendsLinkToNull()
    {
        Workflow.PushPlan = (b, _) => Plan(b, Dev, [AutoLinked()]);
        Workflow.SecretChoicePlan = (b, e, choices) => choices.Any(c => c.LinkTo is null) ? Plan(b, e, [NewSecret()]) : Plan(b, e, [AutoLinked()]);
        var cut = RenderSync(Seed(WithVault()));
        Assert.Contains("Link to existing secret", cut.Markup);

        Click(cut, "Create new secret");

        cut.WaitForAssertion(() => Assert.Equal([new SecretChoice("Api:Key", ConfigScope.Service, null)], Workflow.SecretChoices[^1]));
        cut.WaitForAssertion(() => Assert.Contains("New secret", cut.Markup));
        Assert.Empty(cut.FindAll(".az-sync-createnew"));
        Assert.Contains("Link to existing", string.Join("|", cut.FindAll("fluent-button").Select(b => b.TextContent.Trim())));
    }

    [Fact]
    public void LinkExisting_NameTheVaultDoesNotList_IsRefusedInThePanel()
    {
        Workflow.PushPlan = (b, _) => Plan(b, Dev, [NewSecret()]);
        var cut = RenderSync(Seed(WithVault()));

        Link(cut).Click();
        cut.WaitForAssertion(() => cut.Find("input[aria-label='Secret name']").Input("typo"));
        Click(cut, "Link secret");

        cut.WaitForAssertion(() => Assert.Contains("No enabled secret 'typo'", cut.Find(".az-secret-link-unknown").TextContent));
        Assert.DoesNotContain(Workflow.SecretChoices, c => c.Count > 0);
    }

    [Fact]
    public void LinkExisting_ThatCannotBePlanned_IsUndone_AndTheReviewStaysUsable()
    {
        SecretNames.Failure = new InvalidOperationException("403 forbidden");
        Workflow.PushPlan = (b, _) => Plan(b, Dev, [NewSecret()]);
        Workflow.SecretChoicePlan = (b, e, choices) => choices.Count > 0 ? throw new ArgumentException("secret 'typo' was not found") : Plan(b, e, [NewSecret()]);
        var cut = RenderSync(Seed(WithVault()));

        Link(cut).Click();
        cut.WaitForAssertion(() => cut.Find("input[aria-label='Secret name']").Input("typo"));
        Click(cut, "Link secret");

        cut.WaitForAssertion(() => Assert.Equal([1, 0], Workflow.SecretChoices.TakeLast(2).Select(c => c.Count)));
        cut.WaitForAssertion(() => Assert.NotNull(Link(cut)));
    }

    [Fact]
    public void SecretWithoutAVault_IsShownAndSelectedByItsKey()
    {
        Workflow.PushPlan = (b, _) => Plan(b, Dev, [new(ChangeKind.CreateSecret, null, null, "orders--Api--Key", new SecretString(Sentinel)) { PendingKey = "Api:Key", PendingScope = ConfigScope.Service }]) with { RequiresVaultChoice = true };
        var cut = RenderSync(Seed(WithVault()));

        var check = cut.Find("tbody input.az-sync-check");
        Assert.True(check.HasAttribute("checked"));
        Assert.False(check.HasAttribute("disabled"));
        Assert.Contains("Api:Key", cut.Find("tbody tr").TextContent);
    }

    [Fact]
    public void ExistingKeyOfTheLocalFiles_HasNoLinkSwitch()
    {
        Workflow.PushPlan = (b, _) => Plan(b, Dev, [NewSecret() with { Before = new ConfigEntry("Api:Key", ConfigScope.Service, new ConfigValue.KeyVaultRef(OwnUri)) }]);
        var cut = RenderSync(Seed(WithVault()));

        Assert.Empty(cut.FindAll(".az-sync-link"));
    }

    [Fact]
    public void DraftRow_OffersOnlyLinkExisting_AndLinksThroughTheDraft()
    {
        Workflow.DraftPlan = d => Plan(d.Binding, d.Environment, [NewSecret()]);
        var session = Seed(WithVault(), view: SyncView.Draft);
        session.SetDraft("dev", Draft(Dev, WithVault()), 1);
        var cut = RenderSync(session);
        Assert.Empty(cut.FindAll(".az-sync-createnew"));

        Link(cut).Click();
        cut.WaitForAssertion(() => cut.Find("input[aria-label='Secret name']").Input("shared--key"));
        Click(cut, "Link secret");

        cut.WaitForAssertion(() => Assert.Equal([(new DraftKey(ConfigScope.Service, "Api:Key"), "shared--key")], Drafts.Linked));
        Assert.Empty(Workflow.SecretChoices);
    }
}
