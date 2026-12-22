using AzCfg.Core.Model;
using AzCfg.Ui.Application.Sync;

namespace AzCfg.Ui.Tests.Application.Sync;

/// <summary><see cref="IDraftService.CompleteAsync"/>: after a partial apply the applied keys stop being pending, everything else stays.</summary>
public sealed class DraftCompleteTests
{
    private static readonly DraftKey Host = new(ConfigScope.Service, "Db:Host");
    private static readonly DraftKey Port = new(ConfigScope.Service, "Db:Port");
    private static readonly DraftKey Token = new(ConfigScope.Service, "Api:Token");

    private static async Task<(SyncWorld World, RemoteDraft Draft)> EditedAsync()
    {
        var w = new SyncWorld();
        w.Seed("Db:Host", "h1");
        w.Seed("Db:Port", "1");
        var draft = await w.Drafts.StartAsync(w.Binding, w.Env, w.Ct);
        draft = w.Drafts.SetValue(draft, Host, "h2");
        draft = w.Drafts.SetValue(draft, Port, "2");
        draft = w.Drafts.SetSecretValue(draft, Token, new SecretString(SyncWorld.Sentinel));
        return (w, draft);
    }

    [Fact]
    public async Task CompleteAsync_AppliedKeyLeavesPending_OtherEditsAndSecretValuesStay()
    {
        var (w, draft) = await EditedAsync();
        var preview = w.Workflow.Select(await w.Workflow.PreviewDraftAsync(draft, w.Ct), new HashSet<string> { "Db:Host" });
        await w.Workflow.ApplyAsync(preview, new ApplyConfirmation(null, false), w.Ct);

        var completed = await w.Drafts.CompleteAsync(draft, ["Db:Host"], w.Ct);

        Assert.Equal([Token, Port], w.Drafts.PendingKeys(completed));
        Assert.Equal(SyncWorld.Sentinel, completed.Secrets[Token].Value.Reveal());
        var rest = await w.Workflow.PreviewDraftAsync(completed, w.Ct);
        Assert.Empty(rest.Conflicts);
        Assert.Equal(["Api:Token", "Db:Port"], rest.Changes.Select(c => c.Key).Order(StringComparer.Ordinal));
        Assert.Equal("h2", w.Remote("Db:Host"));
    }

    [Fact]
    public async Task CompleteAsync_AppliedSecretKey_DropsItsPendingValueOnly()
    {
        var (w, draft) = await EditedAsync();
        var preview = w.Workflow.Select(await w.Workflow.PreviewDraftAsync(draft, w.Ct), new HashSet<string> { "Api:Token" });
        await w.Workflow.ApplyAsync(preview, new ApplyConfirmation(null, false), w.Ct);

        var completed = await w.Drafts.CompleteAsync(draft, ["Api:Token"], w.Ct);

        Assert.Empty(completed.Secrets);
        Assert.Equal([Host, Port], w.Drafts.PendingKeys(completed));
    }

    [Fact]
    public async Task CompleteAsync_EverythingApplied_LeavesNothingPending()
    {
        var (w, draft) = await EditedAsync();
        var preview = await w.Workflow.PreviewDraftAsync(draft, w.Ct);
        await w.Workflow.ApplyAsync(preview, new ApplyConfirmation(null, false), w.Ct);

        var completed = await w.Drafts.CompleteAsync(draft, ["Db:Host", "Db:Port", "Api:Token"], w.Ct);

        Assert.Empty(w.Drafts.PendingKeys(completed));
        Assert.Empty(completed.Secrets);
    }

    [Fact]
    public async Task CompleteAsync_NeverPutsASecretValueIntoTheTexts()
    {
        var (w, draft) = await EditedAsync();

        var completed = await w.Drafts.CompleteAsync(draft, ["Db:Host"], w.Ct);

        Assert.DoesNotContain(SyncWorld.Sentinel, completed.Json);
        Assert.DoesNotContain(SyncWorld.Sentinel, completed.BaseJson);
        Assert.DoesNotContain(SyncWorld.Sentinel, completed.ToString());
    }
}
