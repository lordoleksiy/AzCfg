using AzCfg.Core.Model;
using AzCfg.Core.Security;
using AzCfg.Core.Sync;
using AzCfg.Core.Tests.Fakes;
using AzCfg.Core.UseCases;

namespace AzCfg.Core.Tests.UseCases;

/// <summary>Pull into a tracked <c>appsettings*.json</c> values target (ADR 0017 D1–D5).</summary>
public sealed class SyncServiceAppSettingsPullTests
{
    private const string SecretText = "CANARY-s3cr3t";
    private const string Csproj = "/repo/Web/Web.csproj";

    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly Uri SecretUri = new("https://vault.vault.azure.net/secrets/Db--Password/v1");
    private static readonly ConfigEnvironment Dev = new("dev", new Uri("https://dev.azconfig.io"), null, false);
    private static readonly ConfigEnvironment Prod = new("prod", new Uri("https://prod.azconfig.io"), null, true);
    private static readonly LocalTargetBinding Values = new(LocalTargetKind.AppSettings, Csproj, LocalFileFormat.NestedJson);
    private static readonly LocalTargetBinding Secrets = new(LocalTargetKind.UserSecrets, Csproj, LocalFileFormat.NestedJson);
    private static readonly LocalValue Logging = new("Logging:LogLevel:Default", "Information");
    private static readonly LocalValue AllowedHosts = new("AllowedHosts", "*");

    private static ConfigEntry Plain(string key, string value, ConfigScope scope = ConfigScope.Service) => new(key, scope, new ConfigValue.Plain(value));

    private static ConfigEntry Secret(string key) => new(key, ConfigScope.Service, new ConfigValue.KeyVaultRef(SecretUri));

    private static ProjectBinding Binding(string? active = null, string[]? ignore = null, LocalTargetBinding? secrets = null) =>
        new("/repo", "web", Values, secrets ?? Secrets, new Dictionary<string, Uri>(), active, ignore);

    private sealed record Setup(SyncService Service, FakeUserStateStore State, FakePatchableLocalTarget File, FakeLocalTarget SecretsTarget);

    private static Setup Create(ConfigEntry[] dev, ConfigEntry[]? prod = null)
    {
        var state = new FakeUserStateStore();
        var file = new FakePatchableLocalTarget { Contents = [Logging, AllowedHosts] };
        var secrets = new FakeLocalTarget(LocalTargetKind.UserSecrets);
        var service = new SyncService(
            new FakeConfigStore([], new() { ["dev"] = dev, ["prod"] = prod ?? dev }),
            new FakeSecretStore(new() { [SecretUri] = SecretText }),
            state,
            new HmacSecretFingerprinter(new byte[32]),
            [file, secrets]);
        return new(service, state, file, secrets);
    }

    private static ConfigState Snapshot(params (string Key, string Value)[] items) =>
        new(items.ToDictionary(i => i.Key, i => new StateItem(i.Key, ConfigScope.Service, new StateValue.Plain(i.Value)), StringComparer.Ordinal));

    [Fact]
    public async Task Pull_PatchesManagedKeys_UnmanagedKeysUntouched_SecretsOnlyToSecretsTarget()
    {
        var s = Create([Plain("Api:Url", "https://api"), Secret("Db:Password")]);

        var result = await s.Service.PullAsync(Binding(), Dev, new PullOptions(), null, Ct);

        Assert.False(result.Blocked);
        Assert.Equal([Logging, AllowedHosts, new LocalValue("Api:Url", "https://api")], s.File.Contents);
        var (_, patch) = Assert.Single(s.File.Patches);
        Assert.Equal([new LocalValue("Api:Url", "https://api")], patch.Set);
        Assert.Empty(patch.Remove);
        Assert.Equal([new LocalValue("Db:Password", SecretText)], Assert.Single(s.SecretsTarget.Writes).Values);
        Assert.DoesNotContain(s.File.Contents, v => v.Value == SecretText);
        Assert.Equal((1, 1), (result.ValuesWritten, result.SecretsWritten));
    }

    [Fact]
    public async Task Pull_RemovesManagedKeyThatDisappearedRemotely_KeepsUnmanaged()
    {
        var s = Create([Plain("Api:Url", "https://api")]);
        s.State.Snapshots["dev"] = Snapshot(("Old:Key", "1"), ("Api:Url", "https://api"));
        s.File.Contents = [Logging, new("Old:Key", "1"), new("Api:Url", "https://api")];

        var result = await s.Service.PullAsync(Binding("dev"), Dev, new PullOptions(), null, Ct);

        Assert.False(result.Blocked);
        Assert.Equal(["Old:Key"], Assert.Single(s.File.Patches).Patch.Remove);
        Assert.Equal([Logging, new LocalValue("Api:Url", "https://api")], s.File.Contents);
    }

    [Fact]
    public async Task Pull_UnmanagedLocalEdits_NeverBlock()
    {
        var s = Create([Plain("Api:Url", "https://api")]);
        s.State.Snapshots["dev"] = Snapshot(("Api:Url", "https://api"));
        s.File.Contents = [new("Logging:LogLevel:Default", "Debug"), new("Api:Url", "https://api")];

        var result = await s.Service.PullAsync(Binding("dev"), Dev, new PullOptions(), null, Ct);

        Assert.False(result.Blocked);
        Assert.Contains(new LocalValue("Logging:LogLevel:Default", "Debug"), s.File.Contents);
    }

    [Fact]
    public async Task Pull_ManagedLocalEdit_IsBlockedWithLocalChangesReason()
    {
        var s = Create([Plain("Api:Url", "https://api")]);
        s.State.Snapshots["dev"] = Snapshot(("Api:Url", "https://api"));
        s.File.Contents = [Logging, new("Api:Url", "https://edited")];

        var result = await s.Service.PullAsync(Binding("dev"), Dev, new PullOptions(), null, Ct);

        Assert.True(result.Blocked);
        Assert.Equal(PullBlockReason.LocalChanges, result.BlockReason);
        Assert.Equal(["Api:Url"], result.LocalChanges);
        Assert.Empty(s.File.Patches);
    }

    [Fact]
    public async Task Pull_ChangedFile_WarnsTrackedFileChangedWithFileName()
    {
        var s = Create([Plain("Api:Url", "https://api")]);
        var binding = Binding() with { ValuesTarget = new(LocalTargetKind.AppSettings, Csproj, LocalFileFormat.NestedJson, "appsettings.Development.json") };

        var result = await s.Service.PullAsync(binding, Dev, new PullOptions(), null, Ct);

        var warning = Assert.Single(result.Warnings, w => w.Kind == SyncWarningKind.TrackedFileChanged);
        Assert.Equal("appsettings.Development.json", warning.Key);
        Assert.Contains("commit or revert appsettings.Development.json", warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Pull_UnchangedFile_IsNotPatchedAndNotReported()
    {
        var s = Create([Plain("Api:Url", "https://api")]);
        s.File.Contents = [Logging, new("Api:Url", "https://api")];

        var result = await s.Service.PullAsync(Binding(), Dev, new PullOptions(), null, Ct);

        Assert.Empty(s.File.Patches);
        Assert.DoesNotContain(result.Warnings, w => w.Kind == SyncWarningKind.TrackedFileChanged);
    }

    [Fact]
    public async Task Pull_PlainValueUnderSecretLikeKey_WarnsWithoutTheValue()
    {
        var s = Create([Plain("Smtp:Password", "plain-pw"), Plain("Api:Url", "u")]);

        var result = await s.Service.PullAsync(Binding(), Dev, new PullOptions(), null, Ct);

        var warning = Assert.Single(result.Warnings, w => w.Kind == SyncWarningKind.SecretLikeKeyInTrackedFile);
        Assert.Equal("Smtp:Password", warning.Key);
        Assert.DoesNotContain("plain-pw", warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Pull_FileValueForKeyVaultKey_IsIgnoredAndWarned()
    {
        var s = Create([Secret("Db:Password")]);
        s.File.Contents = [Logging, new("Db:Password", "file-value")];

        var result = await s.Service.PullAsync(Binding(), Dev, new PullOptions(), null, Ct);

        Assert.False(result.Blocked);
        var warning = Assert.Single(result.Warnings, w => w.Kind == SyncWarningKind.SecretKeyInTrackedFile);
        Assert.Equal("Db:Password", warning.Key);
        Assert.DoesNotContain("file-value", warning.Message, StringComparison.Ordinal);
        Assert.Empty(s.File.Patches);
        Assert.Equal([new LocalValue("Db:Password", SecretText)], Assert.Single(s.SecretsTarget.Writes).Values);
    }

    [Fact]
    public async Task Pull_FileValueForKnownSecret_DoesNotBlockAndIsNotALocalChange()
    {
        var s = Create([Secret("Db:Password")]);
        var fingerprint = new HmacSecretFingerprinter(new byte[32]).Fingerprint(new SecretString(SecretText));
        s.State.Snapshots["dev"] = new(new Dictionary<string, StateItem>
        {
            ["Db:Password"] = new("Db:Password", ConfigScope.Service, new StateValue.Secret(SecretUri, fingerprint)),
        });
        s.File.Contents = [new("Db:Password", "file-value")];
        s.SecretsTarget.Contents = [new("Db:Password", SecretText)];

        var result = await s.Service.PullAsync(Binding("dev"), Dev, new PullOptions(), null, Ct);

        Assert.False(result.Blocked);
    }

    [Fact]
    public async Task Pull_RemoteKeyTurnedIntoKeyVaultReference_DoesNotBlock_KeepsTheFileValueWithWarning()
    {
        var s = Create([Secret("Db:Password")]);
        s.State.Snapshots["dev"] = Snapshot(("Db:Password", "old-plain"));
        s.File.Contents = [Logging, new("Db:Password", "old-plain")];

        var status = await s.Service.StatusAsync(Binding("dev"), Dev, Ct);
        var result = await s.Service.PullAsync(Binding("dev"), Dev, new PullOptions(), null, Ct);

        Assert.Equal((0, 1), (status.LocalChanges, status.RemoteChanges));
        Assert.Empty(status.Conflicts);
        Assert.Empty(status.BlockedKeys);
        Assert.False(result.Blocked);
        Assert.Contains(new LocalValue("Db:Password", "old-plain"), s.File.Contents);
        Assert.Equal([new LocalValue("Db:Password", SecretText)], Assert.Single(s.SecretsTarget.Writes).Values);
        Assert.Contains(result.Warnings, w => w is { Kind: SyncWarningKind.SecretKeyInTrackedFile, Key: "Db:Password" });
    }

    [Fact]
    public async Task PullSelected_ProtectedEnvironment_NeedsTheTypedName()
    {
        var s = Create([Plain("Api:Url", "new")], [Plain("Api:Url", "new")]);
        s.State.Snapshots["prod"] = Snapshot(("Api:Url", "old"));
        s.File.Contents = [new("Api:Url", "old")];

        var blocked = await s.Service.PullSelectedAsync(Binding("prod"), Prod, ["Api:Url"], Ct);
        var unconfirmed = await s.Service.PullSelectedAsync(Binding("prod"), Prod, ["Api:Url"], new PullOptions(), Ct);
        Assert.Empty(s.File.Patches);
        var confirmed = await s.Service.PullSelectedAsync(Binding("prod"), Prod, ["Api:Url"], new PullOptions(ConfirmedEnvironment: "prod"), Ct);

        Assert.Equal(PullBlockReason.EnvironmentNotConfirmed, blocked.BlockReason);
        Assert.Equal(PullBlockReason.EnvironmentNotConfirmed, unconfirmed.BlockReason);
        Assert.False(confirmed.Blocked);
        Assert.Single(s.File.Patches);
    }

    [Fact]
    public async Task ResolveConflictKeepRemote_ProtectedTrackedFile_Throws()
    {
        var s = Create([Plain("Api:Url", "new")], [Plain("Api:Url", "new")]);
        s.State.Snapshots["prod"] = Snapshot(("Api:Url", "old"));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => s.Service.ResolveConflictAsync(Binding("prod"), Prod, "Api:Url", ConflictResolution.KeepRemote, Ct));

        Assert.Empty(s.File.Patches);
    }

    [Fact]
    public async Task Pull_ProtectedEnvironment_WithoutTypedName_IsBlockedAndWritesNothing()
    {
        var s = Create([Plain("Api:Url", "u"), Secret("Db:Password")]);

        var result = await s.Service.PullAsync(Binding(), Prod, new PullOptions(Force: true), null, Ct);

        Assert.True(result.Blocked);
        Assert.Equal(PullBlockReason.EnvironmentNotConfirmed, result.BlockReason);
        Assert.Empty(s.File.Patches);
        Assert.Empty(s.SecretsTarget.Writes);
        Assert.Null(s.State.SavedSnapshot);
        Assert.Null(s.State.Binding);
    }

    [Fact]
    public async Task Pull_ProtectedEnvironment_OldOverload_IsBlocked()
    {
        var s = Create([Plain("Api:Url", "u")]);

        var result = await s.Service.PullAsync(Binding(), Prod, null, false, Ct);

        Assert.Equal(PullBlockReason.EnvironmentNotConfirmed, result.BlockReason);
        Assert.Empty(s.File.Patches);
    }

    [Fact]
    public async Task Pull_ProtectedEnvironment_TypedNameIgnoringCase_Pulls()
    {
        var s = Create([Plain("Api:Url", "u")]);

        var result = await s.Service.PullAsync(Binding(), Prod, new PullOptions(ConfirmedEnvironment: "PROD"), null, Ct);

        Assert.False(result.Blocked);
        Assert.Single(s.File.Patches);
    }

    [Fact]
    public async Task Pull_ProtectedEnvironment_UntrackedValuesTarget_NeedsNoTypedName()
    {
        var state = new FakeUserStateStore();
        var values = new FakeLocalTarget(LocalTargetKind.AppSettingsLocal);
        var service = new SyncService(
            new FakeConfigStore([], new() { ["prod"] = [Plain("Api:Url", "u")] }),
            new FakeSecretStore([]),
            state,
            new HmacSecretFingerprinter(new byte[32]),
            [values, new FakeLocalTarget(LocalTargetKind.UserSecrets)]);
        var binding = Binding() with { ValuesTarget = new(LocalTargetKind.AppSettingsLocal, Csproj, LocalFileFormat.NestedJson) };

        var result = await service.PullAsync(binding, Prod, new PullOptions(), null, Ct);

        Assert.False(result.Blocked);
        Assert.Single(values.Writes);
    }

    [Fact]
    public async Task Pull_UnpatchableFile_IsBlockedBeforeAnyWrite_EvenForced()
    {
        var s = Create([Plain("Api:Url", "u"), Secret("Db:Password")]);
        s.File.BlockReason = "the file has a construct that cannot be kept";

        var result = await s.Service.PullAsync(Binding(), Dev, new PullOptions(Force: true), null, Ct);

        Assert.True(result.Blocked);
        Assert.Equal(PullBlockReason.TargetNotPatchable, result.BlockReason);
        Assert.Equal("the file has a construct that cannot be kept", result.BlockDetail);
        Assert.Empty(s.SecretsTarget.Writes);
        Assert.Null(s.State.SavedSnapshot);
    }

    [Fact]
    public async Task Pull_PatchFailsAfterCheckPassed_IsBlocked_SecretsAndSnapshotNotWritten()
    {
        var s = Create([Plain("Api", "u"), Secret("Db:Password")]);
        s.File.PatchFailure = "'Api' is an object in appsettings.json";

        var result = await s.Service.PullAsync(Binding(), Dev, new PullOptions(), null, Ct);

        Assert.True(result.Blocked);
        Assert.Equal(PullBlockReason.TargetNotPatchable, result.BlockReason);
        Assert.Equal("'Api' is an object in appsettings.json", result.BlockDetail);
        Assert.Equal([Logging, AllowedHosts], s.File.Contents);
        Assert.Empty(s.SecretsTarget.Writes);
        Assert.Null(s.State.SavedSnapshot);
        Assert.Null(s.State.Binding);
    }

    [Fact]
    public async Task PullSelected_PatchFailsAfterCheckPassed_IsBlocked_SecretsAndSnapshotNotWritten()
    {
        var s = Create([Plain("Api", "u"), Secret("Db:Password")]);
        s.State.Snapshots["dev"] = Snapshot(("Api", "old"));
        s.File.PatchFailure = "'Api' is an object in appsettings.json";

        var result = await s.Service.PullSelectedAsync(Binding("dev"), Dev, ["Api", "Db:Password"], Ct);

        Assert.True(result.Blocked);
        Assert.Equal(PullBlockReason.TargetNotPatchable, result.BlockReason);
        Assert.Empty(s.SecretsTarget.Writes);
        Assert.Null(s.State.SavedSnapshot);
    }

    [Fact]
    public async Task Pull_AppSettingsAsSecretsTarget_ThrowsBeforeAnyWrite()
    {
        var s = Create([Plain("Api:Url", "u"), Secret("Db:Password")]);

        await Assert.ThrowsAsync<InvalidOperationException>(() => s.Service.PullAsync(Binding(secrets: Values), Dev, new PullOptions(), null, Ct));

        Assert.Empty(s.File.Patches);
        Assert.Null(s.State.SavedSnapshot);
    }

    [Fact]
    public async Task Pull_KeyVaultReferenceWithoutSecretsTarget_CannotReachTheTrackedFile()
    {
        // ADR 0017 D2: a binding whose only target is the tracked file has no secrets target; the pull refuses before any write.
        var s = Create([Secret("Db:Password")]);
        var tracked = new LocalTargetBinding(LocalTargetKind.AppSettings, Csproj, LocalFileFormat.NestedJson, "appsettings.Development.json");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => s.Service.PullAsync(Binding(secrets: tracked) with { ValuesTarget = tracked }, Dev, new PullOptions(Force: true), null, Ct));

        Assert.Contains("secrets", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(s.File.Contents, v => v.Value == SecretText);
        Assert.Empty(s.File.Patches);
    }

    [Fact]
    public async Task Pull_GitIgnoreMode_NeverGitIgnoresTheTrackedFile()
    {
        var s = Create([Plain("Api:Url", "u")]);
        s.State.Profile = new UserProfile([], GitIgnoreLocalFiles: true);

        await s.Service.PullAsync(Binding(), Dev, new PullOptions(), null, Ct);

        Assert.Empty(s.File.EnsureGitIgnoredCalls);
        Assert.Single(s.SecretsTarget.EnsureGitIgnoredCalls);
    }

    [Fact]
    public async Task Pull_IgnoredKeys_AreNeitherSetNorRemoved()
    {
        var s = Create([Plain("Feature:Flag", "remote"), Plain("Api:Url", "u")]);
        s.State.Snapshots["dev"] = Snapshot(("Local:Only", "1"));
        s.File.Contents = [new("Feature:Flag", "mine"), new("Local:Only", "1")];

        var result = await s.Service.PullAsync(Binding("dev", ["Feature:*", "Local:*"]), Dev, new PullOptions(Force: true), null, Ct);

        Assert.Equal(["Feature:Flag"], result.Ignored);
        var patch = Assert.Single(s.File.Patches).Patch;
        Assert.Equal(["Api:Url"], patch.Set.Select(v => v.Key));
        Assert.Empty(patch.Remove);
    }

    [Fact]
    public async Task Pull_GlobalKey_KeepsItsScopeInThePatch()
    {
        var s = Create([Plain("Shared:Url", "g", ConfigScope.Global)]);

        await s.Service.PullAsync(Binding(), Dev, new PullOptions(), null, Ct);

        Assert.Equal([new LocalValue("Shared:Url", "g", ConfigScope.Global)], Assert.Single(s.File.Patches).Patch.Set);
    }

    [Fact]
    public async Task Pull_UntrackedTarget_BlockedResult_HasLocalChangesReason()
    {
        var state = new FakeUserStateStore();
        var values = new FakeLocalTarget(LocalTargetKind.AppSettingsLocal) { Contents = [new("A", "edited")] };
        state.Snapshots["dev"] = Snapshot(("A", "1"));
        var service = new SyncService(
            new FakeConfigStore([], new() { ["dev"] = [Plain("A", "1")] }),
            new FakeSecretStore([]),
            state,
            new HmacSecretFingerprinter(new byte[32]),
            [values, new FakeLocalTarget(LocalTargetKind.UserSecrets)]);
        var binding = Binding("dev") with { ValuesTarget = new(LocalTargetKind.AppSettingsLocal, Csproj, LocalFileFormat.NestedJson) };

        var result = await service.PullAsync(binding, Dev, new PullOptions(), null, Ct);

        Assert.True(result.Blocked);
        Assert.Equal(PullBlockReason.LocalChanges, result.BlockReason);
    }

    [Fact]
    public async Task PullSelected_PatchesOnlyTheSelectedKey_AndWarnsTrackedFileChanged()
    {
        var s = Create([Plain("Api:Url", "new"), Plain("Other", "remote")]);
        s.State.Snapshots["dev"] = Snapshot(("Api:Url", "old"), ("Other", "old"));
        s.File.Contents = [Logging, new("Api:Url", "old"), new("Other", "old")];

        var result = await s.Service.PullSelectedAsync(Binding("dev"), Dev, ["Api:Url"], Ct);

        var patch = Assert.Single(s.File.Patches).Patch;
        Assert.Equal([new LocalValue("Api:Url", "new")], patch.Set);
        Assert.Empty(patch.Remove);
        Assert.Contains(new LocalValue("Other", "old"), s.File.Contents);
        Assert.Contains(result.Warnings, w => w.Kind == SyncWarningKind.TrackedFileChanged && w.Key == "appsettings.json");
    }

    [Fact]
    public async Task PullSelected_UnmanagedKeyMissingRemotely_IsNotRemoved()
    {
        var s = Create([Plain("Api:Url", "u")]);
        s.State.Snapshots["dev"] = Snapshot(("Api:Url", "u"));
        s.File.Contents = [Logging, new("Api:Url", "u")];

        await s.Service.PullSelectedAsync(Binding("dev"), Dev, [Logging.Key], Ct);

        Assert.Empty(s.File.Patches);
        Assert.Contains(Logging, s.File.Contents);
    }

    [Fact]
    public async Task PullSelected_UnpatchableFile_IsBlocked()
    {
        var s = Create([Plain("Api:Url", "u")]);
        s.State.Snapshots["dev"] = Snapshot(("Api:Url", "old"));
        s.File.BlockReason = "cannot keep it";

        var result = await s.Service.PullSelectedAsync(Binding("dev"), Dev, ["Api:Url"], Ct);

        Assert.True(result.Blocked);
        Assert.Equal(PullBlockReason.TargetNotPatchable, result.BlockReason);
        Assert.Null(s.State.SavedSnapshot);
    }

    [Fact]
    public async Task UnmanagedLocalKeys_TrackedFileKeysAreNeverOverwritten_SoNotListed()
    {
        var s = Create([]);
        s.SecretsTarget.Contents = [new("Db:Password", "x")];

        Assert.Equal(["Db:Password"], await s.Service.UnmanagedLocalKeysAsync(Binding(), Ct));
    }
}
