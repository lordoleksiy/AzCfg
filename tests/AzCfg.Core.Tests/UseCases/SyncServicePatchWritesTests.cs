using AzCfg.Core.Model;
using AzCfg.Core.Security;
using AzCfg.Core.Sync;
using AzCfg.Core.Tests.Fakes;
using AzCfg.Core.UseCases;

namespace AzCfg.Core.Tests.UseCases;

/// <summary>ADR 0019 D1: pulls change existing local files only through patches (every target kind), checked before anything is written.</summary>
public sealed class SyncServicePatchWritesTests
{
    private const string SecretText = "CANARY-s3cr3t";
    private const string Csproj = "/repo/Web/Web.csproj";

    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly Uri SecretUri = new("https://vault.vault.azure.net/secrets/Db--Password/v1");
    private static readonly ConfigEnvironment Dev = new("dev", new Uri("https://dev.azconfig.io"), null, false);
    private static readonly LocalTargetBinding Values = new(LocalTargetKind.AppSettingsLocal, Csproj, LocalFileFormat.NestedJson);
    private static readonly LocalTargetBinding Secrets = new(LocalTargetKind.UserSecrets, Csproj, LocalFileFormat.NestedJson);

    private static ConfigEntry Plain(string key, string value) => new(key, ConfigScope.Service, new ConfigValue.Plain(value));

    private static ConfigEntry Secret(string key) => new(key, ConfigScope.Service, new ConfigValue.KeyVaultRef(SecretUri));

    private static ProjectBinding Binding(string? active = null, LocalTargetBinding? secrets = null) =>
        new("/repo", "web", Values, secrets ?? Secrets, new Dictionary<string, Uri>(), active);

    private sealed record Setup(SyncService Service, FakeUserStateStore State, FakePatchableLocalTarget Values, FakePatchableLocalTarget Secrets);

    private static Setup Create(params ConfigEntry[] dev)
    {
        var state = new FakeUserStateStore();
        var values = new FakePatchableLocalTarget(kind: LocalTargetKind.AppSettingsLocal, isSafeForSecrets: true);
        var secrets = new FakePatchableLocalTarget(kind: LocalTargetKind.UserSecrets, isSafeForSecrets: true);
        var service = new SyncService(
            new FakeConfigStore([], new() { ["dev"] = dev }),
            new FakeSecretStore(new() { [SecretUri] = SecretText }),
            state,
            new HmacSecretFingerprinter(new byte[32]),
            [values, secrets]);
        return new(service, state, values, secrets);
    }

    [Fact]
    public async Task Pull_ExistingFiles_PatchesOnlyChangedKeys_AndRemovesStaleOnes()
    {
        var s = Create(Plain("Api:Url", "https://new"), Plain("Api:Timeout", "30"), Secret("Db:Password"));
        s.Values.Contents = [new("Api:Url", "https://old"), new("Api:Timeout", "30"), new("Stale", "1")];
        s.Secrets.Contents = [new("Db:Password", "old-secret")];

        var result = await s.Service.PullAsync(Binding(), Dev, new PullOptions { Force = true }, null, Ct);

        Assert.False(result.Blocked);
        var (_, valuesPatch) = Assert.Single(s.Values.Patches);
        Assert.Equal([new LocalValue("Api:Url", "https://new")], valuesPatch.Set);
        Assert.Equal(["Stale"], valuesPatch.Remove);
        var (_, secretsPatch) = Assert.Single(s.Secrets.Patches);
        Assert.Equal([new LocalValue("Db:Password", SecretText)], secretsPatch.Set);
        Assert.Empty(secretsPatch.Remove);
        Assert.Empty(s.Values.Writes);
        Assert.Empty(s.Secrets.Writes);
        Assert.Null(valuesPatch.ExpectedStamp);
    }

    [Fact]
    public async Task Pull_NothingChanges_WritesNothing()
    {
        var s = Create(Plain("Api:Url", "https://same"));
        s.Values.Contents = [new("Api:Url", "https://same")];

        await s.Service.PullAsync(Binding(), Dev, new PullOptions { Force = true }, null, Ct);

        Assert.Empty(s.Values.Patches);
        Assert.Empty(s.Secrets.Patches);
    }

    [Fact]
    public async Task Pull_MissingFiles_AreCreatedByPatch()
    {
        var s = Create(Plain("Api:Url", "https://new"), Secret("Db:Password"));

        var result = await s.Service.PullAsync(Binding(), Dev, new PullOptions(), null, Ct);

        Assert.False(result.Blocked);
        Assert.Equal([new LocalValue("Api:Url", "https://new")], s.Values.Contents);
        Assert.Equal([new LocalValue("Db:Password", SecretText)], s.Secrets.Contents);
    }

    [Fact]
    public async Task Pull_SharedTarget_PatchesTheOneFileWithValuesAndSecrets()
    {
        var s = Create(Plain("Api:Url", "https://new"), Secret("Db:Password"));
        s.Secrets.Contents = [new("Api:Url", "https://old"), new("Keep", "k")];
        var binding = Binding() with { ValuesTarget = Secrets };

        var result = await s.Service.PullAsync(binding, Dev, new PullOptions { Force = true }, null, Ct);

        Assert.False(result.Blocked);
        var (_, patch) = Assert.Single(s.Secrets.Patches);
        Assert.Equal([new LocalValue("Api:Url", "https://new"), new LocalValue("Db:Password", SecretText)], patch.Set);
        Assert.Equal(["Keep"], patch.Remove);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pull_UnpatchableTarget_BlocksBeforeAnythingIsWritten(bool blockSecrets)
    {
        var s = Create(Plain("Api:Url", "https://new"), Secret("Db:Password"));
        s.Values.Contents = [new("Api:Url", "https://old")];
        s.Secrets.Contents = [new("Db:Password", "old-secret")];
        (blockSecrets ? s.Secrets : s.Values).BlockReason = "cannot be patched in place: it is not valid JSON";

        var result = await s.Service.PullAsync(Binding(), Dev, new PullOptions { Force = true }, null, Ct);

        Assert.True(result.Blocked);
        Assert.Equal(PullBlockReason.TargetNotPatchable, result.BlockReason);
        Assert.Contains("not valid JSON", result.BlockDetail, StringComparison.Ordinal);
        Assert.Empty(s.Values.Patches);
        Assert.Empty(s.Secrets.Patches);
        Assert.Null(s.State.Snapshots.GetValueOrDefault("dev"));
    }

    [Fact]
    public async Task Pull_PatchFailure_BlocksWithTheValueFreeReason_AndSavesNoSnapshot()
    {
        var s = Create(Plain("Api:Url", "https://new"));
        s.Values.Contents = [new("Api:Url", "https://old")];
        s.Values.PatchFailure = "key 'Api:Url' is an object in the file";

        var result = await s.Service.PullAsync(Binding(), Dev, new PullOptions { Force = true }, null, Ct);

        Assert.True(result.Blocked);
        Assert.Equal(PullBlockReason.TargetNotPatchable, result.BlockReason);
        Assert.Null(s.State.Snapshots.GetValueOrDefault("dev"));
    }

    [Fact]
    public async Task PullSelected_PatchesOnlyTheSelectedKey()
    {
        var s = Create(Plain("Api:Url", "https://new"), Plain("Api:Timeout", "60"));
        s.Values.Contents = [new("Api:Url", "https://old"), new("Api:Timeout", "30")];

        var result = await s.Service.PullSelectedAsync(Binding("dev"), Dev, ["Api:Url"], new PullOptions(ConfirmUnmanaged: true), Ct);

        Assert.False(result.Blocked);
        var (_, patch) = Assert.Single(s.Values.Patches);
        Assert.Equal([new LocalValue("Api:Url", "https://new")], patch.Set);
        Assert.Contains(new LocalValue("Api:Timeout", "30"), s.Values.Contents);
    }

    [Fact]
    public async Task PullSelected_UnpatchableTarget_BlocksBeforeAnythingIsWritten()
    {
        var s = Create(Plain("Api:Url", "https://new"), Secret("Db:Password"));
        s.Values.Contents = [new("Api:Url", "https://old")];
        s.Secrets.BlockReason = "cannot be patched in place: it is not valid JSON";

        var result = await s.Service.PullSelectedAsync(Binding("dev"), Dev, ["Api:Url", "Db:Password"], new PullOptions(), Ct);

        Assert.True(result.Blocked);
        Assert.Equal(PullBlockReason.TargetNotPatchable, result.BlockReason);
        Assert.Empty(s.Values.Patches);
        Assert.Empty(s.Secrets.Patches);
    }

    [Fact]
    public async Task ResolveConflict_KeepRemote_PatchesTheKey_AndFailsClearlyWhenBlocked()
    {
        var s = Create(Plain("Api:Url", "https://new"));
        s.Values.Contents = [new("Api:Url", "https://edited"), new("Other", "o")];

        await s.Service.ResolveConflictAsync(Binding("dev"), Dev, "Api:Url", ConflictResolution.KeepRemote, Ct);

        Assert.Equal([new LocalValue("Api:Url", "https://new"), new LocalValue("Other", "o")], s.Values.Contents);
        Assert.Single(s.Values.Patches);

        s.Values.BlockReason = "cannot be patched in place: it is not valid JSON";
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => s.Service.ResolveConflictAsync(Binding("dev"), Dev, "Api:Url", ConflictResolution.KeepRemote, Ct));
        Assert.Contains("not valid JSON", ex.Message, StringComparison.Ordinal);
        Assert.Single(s.Values.Patches);
    }
}
