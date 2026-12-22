using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Sync;

namespace AzCfg.Ui.Tests.Application.Sync;

/// <summary>ADR 0018 amendment 1, A2 in the UI application layer: an existing vault secret blocks Apply until confirmed.</summary>
public sealed class ExistingSecretsWorkflowTests
{
    private static async Task<(SyncWorld World, PushPreview Preview)> DraftOfExistingSecretAsync()
    {
        var w = new SyncWorld();
        w.Seed("Db:Host", "h1");
        w.World.Secrets.Add(w.Vault, "crm--Api--Token", "old-value");
        var draft = w.Drafts.SetSecretValue(await w.Drafts.StartAsync(w.Binding, w.Env, w.Ct), new DraftKey(ConfigScope.Service, "Api:Token"), new SecretString(SyncWorld.Sentinel));
        return (w, await w.Workflow.PreviewDraftAsync(draft, w.Ct));
    }

    [Fact]
    public async Task Check_ExistingSecret_BlocksUntilConfirmed_AndApplyLeavesTheSecretUntouched()
    {
        var (w, preview) = await DraftOfExistingSecretAsync();

        Assert.Equal([ApplyBlock.ExistingSecretNotConfirmed], w.Workflow.Check(preview, new ApplyConfirmation(null, false)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => w.Workflow.ApplyAsync(preview, new ApplyConfirmation(null, false), w.Ct));
        Assert.Equal("old-value", w.World.Secrets.Value(new Uri($"{w.Vault}/secrets/crm--Api--Token")));

        Assert.Empty(w.Workflow.Check(preview, new ApplyConfirmation(null, false, true)));
        await w.Workflow.ApplyAsync(preview, new ApplyConfirmation(null, false, true), w.Ct);
        Assert.Equal(SyncWorld.Sentinel, w.World.Secrets.Value(new Uri($"{w.Vault}/secrets/crm--Api--Token")));
    }

    [Fact]
    public async Task ExistingSecrets_NamesTheVaultAndSecretOfEachChange()
    {
        var (w, preview) = await DraftOfExistingSecretAsync();

        var pair = Assert.Single(PlanRows.ExistingSecrets(preview.Plan));

        Assert.Equal(new ExistingSecret("Api:Token", "kv-dev.vault.azure.net", "crm--Api--Token"), pair);
        Assert.Empty(PlanRows.ExistingSecrets(w.Workflow.Select(preview, new HashSet<string>()).Plan));
    }

    [Fact]
    public async Task Check_NewSecretThatDoesNotExist_IsNotBlocked()
    {
        var w = new SyncWorld();
        w.Seed("Db:Host", "h1");
        var draft = w.Drafts.SetSecretValue(await w.Drafts.StartAsync(w.Binding, w.Env, w.Ct), new DraftKey(ConfigScope.Service, "Api:Token"), new SecretString(SyncWorld.Sentinel));

        var preview = await w.Workflow.PreviewDraftAsync(draft, w.Ct);

        Assert.Empty(w.Workflow.Check(preview, new ApplyConfirmation(null, false)));
        Assert.Empty(PlanRows.ExistingSecrets(preview.Plan));
    }
}
