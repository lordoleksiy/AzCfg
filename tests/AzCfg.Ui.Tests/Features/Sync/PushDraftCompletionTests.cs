using AzCfg.Core.Model;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Application.Sync;
using Bunit;
using static AzCfg.Ui.Tests.Features.Sync.SyncFixtures;

namespace AzCfg.Ui.Tests.Features.Sync;

/// <summary>After a partial apply of the draft the other pending edits stay (rebased), a failed re-read keeps them and says so.</summary>
public sealed class PushDraftCompletionTests : SyncContext
{
    private static AngleSharp.Dom.IElement Apply(IRenderedComponent<AzCfg.Ui.Features.Sync.SyncMode> cut) => ButtonStartingWith(cut, "Apply");

    private ProjectSession DraftSession(string json = "{\"A\":\"1\"}")
    {
        var session = Seed(Binding(), view: SyncView.Draft);
        session.SetDraft("dev", Draft(Dev) with { Json = json }, 2);
        return session;
    }

    [Fact]
    public void PartialApply_UnselectedChange_KeepsTheDraftRebasedOnTheAppliedKeys()
    {
        var session = DraftSession();
        var cut = RenderSync(session);
        cut.FindAll("input.az-sync-check").Last().Change(false);
        Apply(cut).Click();
        Click(Providers, "Apply");

        cut.WaitForAssertion(() => Assert.Single(Workflow.Applied));
        cut.WaitForAssertion(() => Assert.Equal([["A"]], Drafts.Completed.Select(c => c.OrderBy(k => k).ToArray())));
        Assert.Equal("{\"completed\":true}", session.DraftFor("dev")!.Json);
        Assert.Equal(1, session.PendingCount("dev"));
    }

    [Fact]
    public void PartialApply_RemovedInTheReview_KeepsTheRemovedEditPending()
    {
        var session = DraftSession();
        var cut = RenderSync(session);
        Apply(cut).Click();
        Providers.WaitForAssertion(() => Providers.Find("fluent-button[aria-label='Remove B']").Click());
        Click(Providers, "Apply");

        cut.WaitForAssertion(() => Assert.Single(Drafts.Completed));
        Assert.Equal(["A"], Drafts.Completed[0]);
        Assert.NotNull(session.DraftFor("dev"));
        Assert.Equal(["A"], Workflow.Applied[0].Preview.Changes.Select(c => c.Key));
    }

    [Fact]
    public void PartialApply_NothingPendingAfterTheRebase_DropsTheDraft()
    {
        Drafts.Pending = [];
        var session = DraftSession();
        var cut = RenderSync(session);
        cut.FindAll("input.az-sync-check").Last().Change(false);
        Apply(cut).Click();
        Click(Providers, "Apply");

        cut.WaitForAssertion(() => Assert.Null(session.DraftFor("dev")));
    }

    [Fact]
    public void PartialApply_RereadFails_KeepsTheDraftAndTellsTheUser()
    {
        Drafts.CompleteFailure = new InvalidOperationException("offline");
        var session = DraftSession();
        var cut = RenderSync(session);
        cut.FindAll("input.az-sync-check").Last().Change(false);
        Apply(cut).Click();
        Click(Providers, "Apply");

        cut.WaitForAssertion(() => Assert.Single(Workflow.Applied));
        cut.WaitForAssertion(() => Assert.Contains("could not be refreshed", cut.Markup));
        Assert.Equal("{\"A\":\"1\"}", session.DraftFor("dev")!.Json);
        Assert.Equal(2, session.PendingCount("dev"));
    }

    [Fact]
    public void FullApply_StillClearsTheDraftWithoutRereading()
    {
        var session = DraftSession();
        var cut = RenderSync(session);
        Apply(cut).Click();
        Click(Providers, "Apply");

        cut.WaitForAssertion(() => Assert.Null(session.DraftFor("dev")));
        Assert.Empty(Drafts.Completed);
    }
}
