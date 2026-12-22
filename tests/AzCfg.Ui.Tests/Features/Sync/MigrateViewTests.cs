using AzCfg.Core.Migration;
using AzCfg.Core.Model;
using AzCfg.Core.Remotes;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Remotes;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Application.Workspace;
using AzCfg.Ui.Features.Sync;
using Bunit;
using static AzCfg.Ui.Tests.Features.Sync.SyncFixtures;

namespace AzCfg.Ui.Tests.Features.Sync;

public sealed class MigrateViewTests : SyncContext
{
    private static ProjectBinding WithRemote() =>
        Binding() with
        {
            Remotes = [new RemoteBinding("func", RemoteKind.AppServiceSettings, new Dictionary<string, RemoteLocation> { ["dev"] = new(RemoteKind.AppServiceSettings, "func-app") })],
        };

    private static MigrationRow Row(string key, MigrationClassification kind, string? value = "v", string? secret = null, string remote = "func", string service = "orders",
        string? reason = null, string? acValue = null, string? acSecret = null) =>
        new(remote, service, key, kind, reason, value, secret, acValue, acSecret);

    private ProjectSession Open(ProjectBinding? binding = null, string env = "dev")
    {
        Migration.Rows =
        [
            Row("A", MigrationClassification.MoveToService),
            Row("B", MigrationClassification.MoveToService),
            Row("Shared", MigrationClassification.GlobalCandidate, reason: "same in billing"),
            Row("Port", MigrationClassification.Keep),
            Row("Done", MigrationClassification.AlreadyThere),
            Row("Mode", MigrationClassification.Drift, value: "x", acValue: "y"),
            Row("Api:Key", MigrationClassification.Drift, value: null, secret: "orders--Api--Key", acSecret: "orders--Api--Other"),
            Row("Other", MigrationClassification.MoveToService, service: "billing"),
            Row("Alien", MigrationClassification.MoveToService, remote: "web"),
        ];
        return Seed(binding ?? WithRemote(), env, SyncView.Migrate);
    }

    private IRenderedComponent<SyncMode> Render(ProjectSession session)
    {
        var cut = RenderSync(session);
        cut.WaitForAssertion(() => Assert.Contains("az-migrate", cut.Markup));
        return cut;
    }

    private static void Check(IRenderedComponent<SyncMode> cut, string key, bool on = true) =>
        cut.Find($"tr[data-key='{key}'] input.az-migrate-check").Change(on);

    [Fact]
    public void Render_ShowsGroupsInOrderWithCountsAndHintsAndHidesOtherProjects()
    {
        var cut = Render(Open());
        var titles = cut.FindAll("h4.az-sync-group-title").Select(h => h.TextContent.Trim()).ToList();
        Assert.Equal(["Move to orders (2)", "Global candidates (1)", "Keep (1)", "Already in App Configuration (1)", "Drift (2)"], titles);
        Assert.Contains("Platform keys stay in App Settings.", cut.Markup);
        Assert.Contains("same in billing", cut.Markup);
        Assert.DoesNotContain("Other", cut.FindAll("td.az-mono").Select(t => t.TextContent.Trim()));
        Assert.DoesNotContain("Alien", cut.Markup);
    }

    [Fact]
    public void Render_LoadsWithEveryBoundProjectOfTheWorkspace()
    {
        var session = Open();
        var other = Binding() with { Service = "billing" };
        Workspace.SetTree(new WorkspaceTree("C:/src", [], [Node(WithRemote()), new ProjectNode(new WorkspaceProject(new ProjectInfo("C:/src/Billing", "C:/src/Billing/B.csproj", "Billing", false, null), []), other), Node(null) with { Binding = null }]));
        Render(session);
        Assert.Equal(["orders", "billing"], Migration.Loaded[^1].Select(b => b.Service).Order().Reverse());
    }

    [Fact]
    public void Render_SecretRows_ShowTheNameNeverAValue()
    {
        var cut = Render(Open());
        var drift = cut.Find("tr[data-key='Api:Key']").TextContent;
        Assert.Contains("orders--Api--Key", drift);
        Assert.Contains("orders--Api--Other", drift);
        var plain = cut.Find("tr[data-key='Mode']").TextContent;
        Assert.Contains("x", plain);
        Assert.Contains("y", plain);
    }

    [Fact]
    public void Render_NoRemotes_HidesTheTabAndFallsBackToPush()
    {
        var cut = RenderSync(Seed(Binding(), "dev", SyncView.Migrate));
        Assert.DoesNotContain("Migrate (", cut.Markup);
        Assert.DoesNotContain("az-migrate", cut.Markup);
    }

    [Fact]
    public void Render_NonActiveEnvironment_StillWorks()
    {
        var cut = Render(Open(env: "prod"));
        Assert.Contains("Move to orders", cut.Markup);
    }

    [Fact]
    public void Copy_IsDisabledUntilARowIsChecked()
    {
        var cut = Render(Open());
        Assert.True(ButtonStartingWith(cut, "Copy to App Configuration").HasAttribute("disabled"));
        Check(cut, "A");
        Assert.False(ButtonStartingWith(cut, "Copy to App Configuration").HasAttribute("disabled"));
    }

    [Fact]
    public void SelectAll_ChecksEveryRowOfTheGroup()
    {
        var cut = Render(Open());
        cut.Find("section[data-group='MoveToService'] input.az-migrate-all").Change(true);
        Assert.All(cut.FindAll("section[data-group='MoveToService'] input.az-migrate-check"), c => Assert.True(c.HasAttribute("checked")));
    }

    [Fact]
    public void Copy_MoveAndGlobal_CreatesTwoPreviewsAndAppliesBoth()
    {
        var providers = Providers;
        var cut = Render(Open());
        Check(cut, "A");
        Check(cut, "Shared");
        ButtonStartingWith(cut, "Copy to App Configuration").Click();
        Click(providers, "Apply");
        providers.WaitForAssertion(() => providers.Find(".az-apply input[type=checkbox]").Change(true));
        Click(providers, "Apply");
        cut.WaitForAssertion(() => Assert.Equal(2, Workflow.Applied.Count));
        Assert.Collection(Migration.Copies,
            c => { Assert.False(c.Global); Assert.Equal(["A"], c.Keys); Assert.Equal("func", c.AppEnv.Remote!.Name); Assert.Null(c.Target.Remote); },
            c => { Assert.True(c.Global); Assert.Equal(["Shared"], c.Keys); });
        Assert.True(Workflow.Applied[1].Confirmation.GlobalConfirmed);
        cut.WaitForAssertion(() => Assert.Contains("Copied 2 settings to App Configuration (dev)", providers.Markup));
        Assert.Equal(2, Migration.Loaded.Count);
    }

    [Fact]
    public void Copy_RemovedRowInTheReview_IsNotCopiedAndNothingElseChanges()
    {
        var providers = Providers;
        var cut = Render(Open());
        Check(cut, "A");
        Check(cut, "B");
        ButtonStartingWith(cut, "Copy to App Configuration").Click();
        providers.WaitForAssertion(() => providers.Find("fluent-button[aria-label='Remove A']").Click());
        Click(providers, "Apply");

        cut.WaitForAssertion(() => Assert.Single(Workflow.Applied));
        Assert.Equal(["B"], Workflow.Applied[0].Preview.Changes.Select(c => c.Key));
        Assert.Equal(ChangeKind.Add, Workflow.Applied[0].Preview.Changes[0].Kind);
        Assert.Empty(Migration.Removals);
        cut.WaitForAssertion(() => Assert.Contains("Copied 1 setting to App Configuration (dev)", providers.Markup));
    }

    [Fact]
    public void RemoveMigrated_RemovedRowInTheReview_StaysInTheApp()
    {
        var providers = Providers;
        var cut = Render(Open());
        Migration.Rows = [Row("Done", MigrationClassification.AlreadyThere), Row("Done2", MigrationClassification.AlreadyThere)];
        ButtonStartingWith(cut, "Remove migrated").Click();
        providers.WaitForAssertion(() => providers.Find("fluent-button[aria-label='Remove Done']").Click());
        Click(providers, "Apply");

        cut.WaitForAssertion(() => Assert.Single(Workflow.Applied));
        Assert.Equal(["Done2"], Workflow.Applied[0].Preview.Changes.Select(c => c.Key));
        Assert.All(Workflow.Applied[0].Preview.Changes, c => Assert.Equal(ChangeKind.Delete, c.Kind));
    }

    [Fact]
    public void Copy_ProtectedEnvironment_RequiresTheTypedName()
    {
        var providers = Providers;
        var cut = Render(Open(Binding("prod") with { Remotes = WithRemote().Remotes }, "prod"));
        Check(cut, "A");
        ButtonStartingWith(cut, "Copy to App Configuration").Click();
        Click(providers, "Apply");
        providers.WaitForAssertion(() => Assert.Contains("Type <strong>prod</strong> to confirm", providers.Markup));
        Click(providers, "Cancel");
        Assert.Empty(Workflow.Applied);
    }

    [Fact]
    public void Copy_ProtectedEnvironmentTyped_Applies()
    {
        var providers = Providers;
        var cut = Render(Open(Binding("prod") with { Remotes = WithRemote().Remotes }, "prod"));
        Check(cut, "A");
        ButtonStartingWith(cut, "Copy to App Configuration").Click();
        Click(providers, "Apply");
        providers.WaitForAssertion(() => providers.Find("input.az-input").Input("prod"));
        Click(providers, "Confirm");
        cut.WaitForAssertion(() => Assert.Single(Workflow.Applied));
        Assert.Equal("prod", Workflow.Applied[0].Confirmation.TypedEnvironmentName);
    }

    [Fact]
    public void MarkKeep_AddsThePatternAndReloads()
    {
        var cut = Render(Open());
        cut.FindAll("tr[data-key='A'] fluent-button").First(b => b.TextContent.Trim() == "Mark Keep").Click();
        cut.WaitForAssertion(() => Assert.Equal([("func", "A")], Remotes.Kept));
        cut.WaitForAssertion(() => Assert.Equal(2, Migration.Loaded.Count));
        Assert.Equal(["A"], CurrentBinding!.Remotes![0].Keep);
    }

    [Fact]
    public void RemoveMigrated_WithoutAlreadyThere_IsDisabled()
    {
        var session = Open();
        Migration.Rows = [Row("A", MigrationClassification.MoveToService)];
        var cut = Render(session);
        Assert.True(ButtonStartingWith(cut, "Remove migrated").HasAttribute("disabled"));
    }

    [Fact]
    public void RemoveMigrated_ShowsTheRestartWarningAndApplies()
    {
        var providers = Providers;
        var cut = Render(Open());
        ButtonStartingWith(cut, "Remove migrated").Click();
        providers.WaitForAssertion(() => Assert.Contains("Applying restarts func-app", providers.Markup));
        Assert.Contains("App Settings of func (dev)", providers.Markup);
        Click(providers, "Apply");
        cut.WaitForAssertion(() => Assert.Single(Workflow.Applied));
        Assert.Equal(ChangeKind.Delete, Workflow.Applied[0].Preview.Changes[0].Kind);
        Assert.Equal("func", Migration.Removals[0].AppEnv.Remote!.Name);
        Assert.Null(Migration.Removals[0].Keys);
    }

    [Fact]
    public void Compare_SetsTheSidesTheKeyAndTheMode()
    {
        var session = Open();
        var cut = Render(session);
        cut.FindAll("tr[data-key='Mode'] fluent-button").First(b => b.TextContent.Trim() == "Compare").Click();
        Assert.Equal(ProjectMode.Compare, session.Mode);
        Assert.Equal("Mode", session.SelectedKey);
        var left = Assert.IsType<CompareSide.Environment>(session.CompareLeft);
        var right = Assert.IsType<CompareSide.Environment>(session.CompareRight);
        Assert.Equal("func", left.Env.Remote!.Name);
        Assert.Null(right.Env.Remote);
        Assert.Equal("dev", right.Env.Name);
    }

    [Fact]
    public void Markup_NeverContainsASecretValue()
    {
        var providers = Providers;
        var session = Open();
        Migration.ExtraChanges =
        [
            new Change(ChangeKind.CreateSecret, null, new ConfigEntry("Api:Key", ConfigScope.Service, new ConfigValue.KeyVaultRef(new Uri("https://kv.vault.azure.net/secrets/orders--Api--Key"))),
                "orders--Api--Key", new SecretString(Sentinel)),
        ];
        var cut = Render(session);
        Check(cut, "A");
        ButtonStartingWith(cut, "Copy to App Configuration").Click();
        providers.WaitForAssertion(() => Assert.Contains("az-apply", providers.Markup));
        Assert.DoesNotContain(Sentinel, cut.Markup);
        Assert.DoesNotContain(Sentinel, providers.Markup);
    }
}
