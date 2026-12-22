using AzCfg.Core.Model;
using AzCfg.Core.Security;
using AzCfg.Core.Sync;
using AzCfg.Core.Tests.Fakes;
using AzCfg.Core.UseCases;

namespace AzCfg.Core.Tests.UseCases;

/// <summary>ADR 0013 amendment 2: a pull without a snapshot never removes or changes local keys silently.</summary>
public sealed class SyncServiceFirstPullTests
{
    private const string SecretText = "canary-secret-value";

    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly Uri SecretUri = new("https://vault.vault.azure.net/secrets/Db--Password/v1");
    private static readonly ConfigEnvironment Env = new("dev", new Uri("https://dev.azconfig.io"), null, false);
    private static readonly LocalTargetBinding Values = new(LocalTargetKind.AppSettingsLocal, "/repo/Orders/Orders.csproj", LocalFileFormat.NestedJson);
    private static readonly LocalTargetBinding Secrets = new(LocalTargetKind.UserSecrets, "/repo/Orders/Orders.csproj", LocalFileFormat.NestedJson);

    private static ConfigEntry Plain(string key, string value) => new(key, ConfigScope.Service, new ConfigValue.Plain(value));
    private static ConfigEntry Secret(string key) => new(key, ConfigScope.Service, new ConfigValue.KeyVaultRef(SecretUri));

    private static ProjectBinding Binding(LocalTargetBinding values, LocalTargetBinding secrets, string? active = null, string[]? ignore = null) =>
        new("/repo", "orders", values, secrets, new Dictionary<string, Uri>(), active, ignore);

    private sealed record Setup(SyncService Service, FakeUserStateStore State, FakeLocalTarget ValuesTarget, FakeLocalTarget SecretsTarget);

    private static Setup Create(params ConfigEntry[] entries)
    {
        var state = new FakeUserStateStore();
        var valuesTarget = new FakeLocalTarget(LocalTargetKind.AppSettingsLocal);
        var secretsTarget = new FakeLocalTarget(LocalTargetKind.UserSecrets);
        var service = new SyncService(
            new FakeConfigStore([], new() { ["dev"] = entries }),
            new FakeSecretStore(new() { [SecretUri] = SecretText }),
            state,
            new HmacSecretFingerprinter(new byte[32]),
            [valuesTarget, secretsTarget]);
        return new(service, state, valuesTarget, secretsTarget);
    }

    private static void AssertNothingWritten(Setup s)
    {
        Assert.Empty(s.ValuesTarget.Writes);
        Assert.Empty(s.SecretsTarget.Writes);
        Assert.Null(s.State.SavedSnapshot);
        Assert.Null(s.State.Binding);
    }

    [Fact]
    public async Task Pull_LocalKeyAbsentRemotely_BlocksBeforeAnyWrite_ListsSortedKeys()
    {
        var s = Create(Plain("A", "1"));
        s.ValuesTarget.Contents = [new("Z:Old", "x"), new("A", "1")];
        s.SecretsTarget.Contents = [new("B", "y")];

        var result = await s.Service.PullAsync(Binding(Values, Secrets), Env, new PullOptions(), null, Ct);

        Assert.True(result.Blocked);
        Assert.Equal(PullBlockReason.UnmanagedLocalKeys, result.BlockReason);
        Assert.Equal(["B", "Z:Old"], result.LocalChanges);
        AssertNothingWritten(s);
    }

    [Fact]
    public async Task Pull_LocalValueDiffers_Blocks()
    {
        var s = Create(Plain("A", "remote"));
        s.ValuesTarget.Contents = [new("A", "local")];

        var result = await s.Service.PullAsync(Binding(Values, Secrets), Env, new PullOptions(), null, Ct);

        Assert.Equal(PullBlockReason.UnmanagedLocalKeys, result.BlockReason);
        Assert.Equal(["A"], result.LocalChanges);
        AssertNothingWritten(s);
    }

    [Fact]
    public async Task Pull_EqualLocalValues_DoNotBlock()
    {
        var s = Create(Plain("A", "1"), Secret("Db:Password"));
        s.ValuesTarget.Contents = [new("A", "1")];
        s.SecretsTarget.Contents = [new("Db:Password", SecretText)];

        var result = await s.Service.PullAsync(Binding(Values, Secrets), Env, new PullOptions(), null, Ct);

        Assert.False(result.Blocked);
        Assert.NotNull(s.State.SavedSnapshot);
    }

    [Fact]
    public async Task Pull_LocalSecretDiffers_BlocksWithoutRevealingValues()
    {
        var s = Create(Secret("Db:Password"));
        s.SecretsTarget.Contents = [new("Db:Password", "local-canary")];

        var result = await s.Service.PullAsync(Binding(Values, Secrets), Env, new PullOptions(), null, Ct);

        Assert.Equal(["Db:Password"], result.LocalChanges);
        Assert.DoesNotContain(SecretText, result.BlockDetail ?? "");
        Assert.DoesNotContain("local-canary", result.BlockDetail ?? "");
    }

    [Fact]
    public async Task Pull_KeyMovesBetweenTargetsWithSameValue_DoesNotBlock()
    {
        var s = Create(Secret("Db:Password"));
        s.ValuesTarget.Contents = [new("Db:Password", SecretText)];

        var result = await s.Service.PullAsync(Binding(Values, Secrets), Env, new PullOptions(), null, Ct);

        Assert.False(result.Blocked);
    }

    [Fact]
    public async Task Pull_SharedTarget_ReadsAndBlocks()
    {
        var s = Create(Plain("A", "1"));
        s.SecretsTarget.Contents = [new("Old", "x")];

        var result = await s.Service.PullAsync(Binding(Secrets, Secrets), Env, new PullOptions(), null, Ct);

        Assert.Equal(["Old"], result.LocalChanges);
        AssertNothingWritten(s);
    }

    [Fact]
    public async Task Pull_IgnoredLocalKeys_AreNotListed_AndGlobalMarkedOnesFollowTheirScope()
    {
        var s = Create(Plain("A", "1"));
        s.ValuesTarget.Contents = [new("Local:Only", "x"), new("Shared:Flag", "y", ConfigScope.Global)];

        var result = await s.Service.PullAsync(Binding(Values, Secrets, ignore: ["Local:*", "global:Shared:*"]), Env, new PullOptions(), null, Ct);

        Assert.False(result.Blocked);
    }

    [Fact]
    public async Task Pull_ConfirmUnmanaged_Continues()
    {
        var s = Create(Plain("A", "1"));
        s.ValuesTarget.Contents = [new("Old", "x")];

        var result = await s.Service.PullAsync(Binding(Values, Secrets), Env, new PullOptions(ConfirmUnmanaged: true), null, Ct);

        Assert.False(result.Blocked);
        Assert.NotEmpty(s.ValuesTarget.Writes);
    }

    [Fact]
    public async Task Pull_Force_Continues()
    {
        var s = Create(Plain("A", "1"));
        s.ValuesTarget.Contents = [new("Old", "x")];

        var result = await s.Service.PullAsync(Binding(Values, Secrets), Env, new PullOptions(Force: true), null, Ct);

        Assert.False(result.Blocked);
    }

    [Fact]
    public async Task Pull_ActiveEnvironmentButMissingSnapshot_Blocks()
    {
        var s = Create(Plain("A", "1"));
        s.ValuesTarget.Contents = [new("Old", "x")];

        var result = await s.Service.PullAsync(Binding(Values, Secrets, "dev"), Env, new PullOptions(), null, Ct);

        Assert.Equal(PullBlockReason.UnmanagedLocalKeys, result.BlockReason);
    }

    [Fact]
    public async Task Pull_WithSnapshot_KeepsLocalChangesBehaviour()
    {
        var s = Create(Plain("A", "1"));
        s.State.Snapshots["dev"] = new(new Dictionary<string, StateItem> { ["A"] = new("A", ConfigScope.Service, new StateValue.Plain("1")) });
        s.ValuesTarget.Contents = [new("A", "1"), new("Extra", "x")];

        var result = await s.Service.PullAsync(Binding(Values, Secrets, "dev"), Env, new PullOptions(), null, Ct);

        Assert.Equal(PullBlockReason.LocalChanges, result.BlockReason);
    }

    [Fact]
    public async Task Pull_TrackedFile_UnmanagedKeysNeverListed_ChangedManagedKeyIs()
    {
        var tracked = new FakePatchableLocalTarget();
        tracked.Contents = [new("Logging:Level", "Info"), new("Other", "z"), new("A", "old")];
        var user = new FakeLocalTarget(LocalTargetKind.UserSecrets);
        var service = new SyncService(
            new FakeConfigStore([], new() { ["dev"] = [Plain("A", "new"), Plain("Logging:Level", "Info")] }),
            new FakeSecretStore([]), new FakeUserStateStore(), new HmacSecretFingerprinter(new byte[32]), [tracked, user]);
        var binding = Binding(new(LocalTargetKind.AppSettings, "/repo/Orders/Orders.csproj", LocalFileFormat.NestedJson), Secrets);

        var result = await service.PullAsync(binding, Env, new PullOptions(), null, Ct);

        Assert.Equal(["A"], result.LocalChanges);
        Assert.Empty(tracked.Patches);
    }

    [Fact]
    public async Task PullSelected_BlocksOnlyForSelectedKeys()
    {
        var s = Create(Plain("A", "remote"), Plain("B", "remote"));
        s.ValuesTarget.Contents = [new("A", "local"), new("B", "local"), new("Other", "x")];

        var result = await s.Service.PullSelectedAsync(Binding(Values, Secrets, "dev"), Env, ["A", "Missing"], new PullOptions(), Ct);

        Assert.Equal(PullBlockReason.UnmanagedLocalKeys, result.BlockReason);
        Assert.Equal(["A"], result.LocalChanges);
        AssertNothingWritten(s);
    }

    [Fact]
    public async Task PullSelected_SelectedKeyAbsentRemotelyButLocal_Blocks_ConfirmContinues()
    {
        var s = Create(Plain("A", "1"));
        s.ValuesTarget.Contents = [new("Gone", "x")];

        var blocked = await s.Service.PullSelectedAsync(Binding(Values, Secrets, "dev"), Env, ["Gone"], new PullOptions(), Ct);
        var ok = await s.Service.PullSelectedAsync(Binding(Values, Secrets, "dev"), Env, ["Gone"], new PullOptions(ConfirmUnmanaged: true), Ct);

        Assert.Equal(["Gone"], blocked.LocalChanges);
        Assert.False(ok.Blocked);
    }

    [Fact]
    public async Task PullSelected_EqualValue_DoesNotBlock()
    {
        var s = Create(Plain("A", "1"));
        s.ValuesTarget.Contents = [new("A", "1")];

        var result = await s.Service.PullSelectedAsync(Binding(Values, Secrets, "dev"), Env, ["A"], new PullOptions(), Ct);

        Assert.False(result.Blocked);
    }
}
