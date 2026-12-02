using AzCfg.Core.Model;
using AzCfg.Core.Security;
using AzCfg.Core.Sync;
using AzCfg.Core.Tests.Fakes;
using AzCfg.Core.UseCases;

namespace AzCfg.Core.Tests.UseCases;

/// <summary>Plan, diff and status of a tracked <c>appsettings*.json</c> values target: managed keys only (ADR 0017 D2, D3).</summary>
public sealed class SyncServiceAppSettingsPushTests
{
    private const string SecretText = "CANARY-s3cr3t";
    private const string Csproj = "/repo/Web/Web.csproj";

    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly Uri SecretUri = new("https://vault.vault.azure.net/secrets/Db--Password/v1");
    private static readonly ConfigEnvironment Dev = new("dev", new Uri("https://dev.azconfig.io"), null, false);
    private static readonly ConfigEnvironment Test = new("test", new Uri("https://test.azconfig.io"), null, false);
    private static readonly LocalTargetBinding Values = new(LocalTargetKind.AppSettings, Csproj, LocalFileFormat.NestedJson);
    private static readonly LocalTargetBinding Secrets = new(LocalTargetKind.UserSecrets, Csproj, LocalFileFormat.NestedJson);
    private static readonly HmacSecretFingerprinter Fingerprinter = new(new byte[32]);

    private static ConfigEntry Plain(string key, string value) => new(key, ConfigScope.Service, new ConfigValue.Plain(value));

    private static ProjectBinding Binding(string? active = "dev", string[]? ignore = null) =>
        new("/repo", "web", Values, Secrets, new Dictionary<string, Uri>(), active, ignore);

    private sealed record Setup(SyncService Service, FakeUserStateStore State, FakePatchableLocalTarget File, FakeLocalTarget SecretsTarget);

    /// <summary>Remote and snapshot hold <c>Api:Url = old</c>; the file holds <c>Api:Url = new</c> and the unmanaged framework keys.</summary>
    private static Setup Create(ConfigEntry[]? dev = null)
    {
        var state = new FakeUserStateStore();
        state.Snapshots["dev"] = new(new Dictionary<string, StateItem>
        {
            ["Api:Url"] = new("Api:Url", ConfigScope.Service, new StateValue.Plain("old")),
        });
        var file = new FakePatchableLocalTarget
        {
            Contents = [new("Logging:LogLevel:Default", "Information"), new("AllowedHosts", "*"), new("Api:Url", "new")],
        };
        var secrets = new FakeLocalTarget(LocalTargetKind.UserSecrets);
        var service = new SyncService(
            new FakeConfigStore([], new() { ["dev"] = dev ?? [Plain("Api:Url", "old")], ["test"] = [] }),
            new FakeSecretStore(new() { [SecretUri] = SecretText }),
            state,
            Fingerprinter,
            [file, secrets]);
        return new(service, state, file, secrets);
    }

    [Fact]
    public async Task PlanPush_UnmanagedKeys_AreLocalOnlyNotChanges()
    {
        var s = Create();

        var plan = await s.Service.PlanPushAsync(Binding(), Dev, new PushSource.LocalFiles(), Ct);

        var change = Assert.Single(plan.Changes);
        Assert.Equal((ChangeKind.Update, "Api:Url"), (change.Kind, change.After!.Key));
        Assert.Equal(["AllowedHosts", "Logging:LogLevel:Default"], plan.LocalOnly);
    }

    [Fact]
    public async Task PlanPush_SelectedUnmanagedKey_IsPlannedAsAdd()
    {
        var s = Create();

        var plan = await s.Service.PlanPushAsync(Binding(), Dev, new PushSource.LocalFiles(IncludeLocalOnly: ["logging:*"]), Ct);

        var added = Assert.Single(plan.Changes, c => c.Kind == ChangeKind.Add);
        Assert.Equal("Logging:LogLevel:Default", added.After!.Key);
        Assert.Equal(["AllowedHosts"], plan.LocalOnly);
    }

    [Fact]
    public async Task PlanPush_IgnoredUnmanagedKey_IsNeitherLocalOnlyNorSelectable()
    {
        var s = Create();

        var plan = await s.Service.PlanPushAsync(Binding(ignore: ["AllowedHosts"]), Dev, new PushSource.LocalFiles(IncludeLocalOnly: ["*"]), Ct);

        Assert.DoesNotContain("AllowedHosts", plan.LocalOnly);
        Assert.DoesNotContain(plan.Changes, c => c.After?.Key == "AllowedHosts");
    }

    [Fact]
    public async Task PlanPush_ToAnotherEnvironment_KeysOfTheActiveSnapshotAreManaged()
    {
        var s = Create();

        var plan = await s.Service.PlanPushAsync(Binding(), Test, new PushSource.LocalFiles(), Ct);

        var change = Assert.Single(plan.Changes);
        Assert.Equal((ChangeKind.Add, "Api:Url"), (change.Kind, change.After!.Key));
        Assert.Equal(["AllowedHosts", "Logging:LogLevel:Default"], plan.LocalOnly);
    }

    [Fact]
    public async Task PlanPush_FileValueOfKeyVaultKey_IsNeverPushed_AndWarned()
    {
        var s = Create([Plain("Api:Url", "old"), new("Db:Password", ConfigScope.Service, new ConfigValue.KeyVaultRef(SecretUri))]);
        s.State.Snapshots["dev"] = new(new Dictionary<string, StateItem>(s.State.Snapshots["dev"].Items)
        {
            ["Db:Password"] = new("Db:Password", ConfigScope.Service, new StateValue.Secret(SecretUri, Fingerprinter.Fingerprint(new SecretString(SecretText)))),
        });
        s.File.Contents = [.. s.File.Contents, new("Db:Password", "file-value")];
        s.SecretsTarget.Contents = [new("Db:Password", SecretText)];

        var plan = await s.Service.PlanPushAsync(Binding(), Dev, new PushSource.LocalFiles(), Ct);

        Assert.DoesNotContain(plan.Changes, c => (c.After ?? c.Before)!.Key == "Db:Password");
        Assert.DoesNotContain("Db:Password", plan.LocalOnly);
        var warning = Assert.Single(plan.Warnings, w => w.Kind == SyncWarningKind.SecretKeyInTrackedFile);
        Assert.Equal("Db:Password", warning.Key);
    }

    [Fact]
    public async Task Diff_UnmanagedKeys_AreLocalOnlyNotItems()
    {
        var s = Create();

        var diff = await s.Service.DiffAsync(Binding(), Dev, Ct);

        Assert.Equal(["Api:Url"], diff.Items.Select(i => i.Key));
        Assert.Equal(["AllowedHosts", "Logging:LogLevel:Default"], diff.LocalOnly);
    }

    [Fact]
    public async Task Status_UnmanagedKeys_AreNotLocalChanges()
    {
        var s = Create();
        s.File.Contents = [new("Logging:LogLevel:Default", "Debug"), new("Api:Url", "old")];

        var status = await s.Service.StatusAsync(Binding(), Dev, Ct);

        Assert.Equal(0, status.LocalChanges);
        Assert.Empty(status.BlockedKeys);
    }
}
