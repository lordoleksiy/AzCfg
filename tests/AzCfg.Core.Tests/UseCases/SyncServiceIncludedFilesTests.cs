using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Core.Security;
using AzCfg.Core.Sync;
using AzCfg.Core.Tests.Fakes;
using AzCfg.Core.UseCases;

namespace AzCfg.Core.Tests.UseCases;

/// <summary>ADR 0020 D3: the duplicate warning/blocker covers files the user included, never an environment override.</summary>
public sealed class SyncServiceIncludedFilesTests
{
    private const string SecretText = "s3cr3t-CANARY";
    private const string Csproj = "/repo/Orders/Orders.csproj";

    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly ConfigEnvironment Env = new("dev", new Uri("https://dev.azconfig.io"), null, false);
    private static readonly LocalTargetBinding Values = new(LocalTargetKind.AppSettingsLocal, Csproj, LocalFileFormat.NestedJson);
    private static readonly LocalTargetBinding Secrets = new(LocalTargetKind.UserSecrets, Csproj, LocalFileFormat.NestedJson);

    /// <summary>A target of one kind with a file per name; a name that is not set does not exist.</summary>
    private sealed class FilesTarget(LocalTargetKind kind) : ILocalTarget
    {
        public Dictionary<string, LocalValue[]> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

        public LocalTargetKind Kind => kind;

        public bool CanHandle(ProjectInfo project) => true;

        public Task<LocalTargetOption> InspectAsync(LocalTargetBinding target, CancellationToken ct) =>
            Task.FromResult(new LocalTargetOption(target, Files.ContainsKey(target.ResolvedFileName), true));

        public Task<IReadOnlyList<LocalValue>> ReadAsync(LocalTargetBinding target, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<LocalValue>>(Files.GetValueOrDefault(target.ResolvedFileName) ?? []);

        public Task WriteAsync(LocalTargetBinding target, IReadOnlyList<LocalValue> values, CancellationToken ct) => throw new NotSupportedException();

        public Task EnsureGitIgnoredAsync(LocalTargetBinding target, CancellationToken ct) => Task.CompletedTask;
    }

    private static (SyncService Service, FilesTarget AppSettings) Create(LocalValue[] local, LocalValue[]? secrets = null)
    {
        var state = new FakeUserStateStore();
        state.Snapshots["dev"] = new(new Dictionary<string, StateItem> { ["A"] = new("A", ConfigScope.Service, new StateValue.Plain("1")) });
        var appSettingsLocal = new FilesTarget(LocalTargetKind.AppSettingsLocal);
        appSettingsLocal.Files["appsettings.local.json"] = local;
        var userSecrets = new FilesTarget(LocalTargetKind.UserSecrets);
        userSecrets.Files["secrets.json"] = secrets ?? [];
        var appSettings = new FilesTarget(LocalTargetKind.AppSettings);
        var service = new SyncService(
            new FakeConfigStore([], new() { ["dev"] = [new("A", ConfigScope.Service, new ConfigValue.Plain("1"), "etag")] }),
            new FakeSecretStore([]),
            state,
            new HmacSecretFingerprinter(new byte[32]),
            [appSettingsLocal, userSecrets, appSettings]);
        return (service, appSettings);
    }

    private static ProjectBinding Binding(params ProjectFileChoice[] choices) =>
        new("/repo", "orders", Values, Secrets, new Dictionary<string, Uri>(), "dev", FileSet: choices.Length == 0 ? null : choices);

    [Fact]
    public async Task StatusAsync_KeyInAnIncludedFileAndTheValuesTarget_WarnsNamingBothFiles()
    {
        var (service, appSettings) = Create([new("A", "2"), new("Dup", "x")]);
        appSettings.Files["appsettings.json"] = [new("Dup", SecretText)];

        var status = await service.StatusAsync(Binding(new ProjectFileChoice("appsettings.json", true)), Env, Ct);

        var warning = Assert.Single(status.Warnings);
        Assert.Equal((SyncWarningKind.DuplicateLocalKey, "Dup"), (warning.Kind, warning.Key));
        Assert.Contains("appsettings.json", warning.Message, StringComparison.Ordinal);
        Assert.Contains("appsettings.local.json", warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(SecretText, warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StatusAsync_WithoutAFileSetOverride_IsUnchanged()
    {
        var (service, appSettings) = Create([new("A", "2"), new("Dup", "x")]);
        appSettings.Files["appsettings.json"] = [new("Dup", "y")];

        Assert.Empty((await service.StatusAsync(Binding(), Env, Ct)).Warnings);
    }

    [Fact]
    public async Task StatusAsync_ExcludedFile_IsNotRead()
    {
        var (service, appSettings) = Create([new("A", "2"), new("Dup", "x")]);
        appSettings.Files["appsettings.json"] = [new("Dup", "y")];

        Assert.Empty((await service.StatusAsync(Binding(new ProjectFileChoice("appsettings.json", false)), Env, Ct)).Warnings);
    }

    [Fact]
    public async Task StatusAsync_EnvironmentOverride_IsNotADuplicate()
    {
        var (service, appSettings) = Create([new("A", "2"), new("Dup", "x")]);
        appSettings.Files["appsettings.Development.json"] = [new("Dup", "y")];

        Assert.Empty((await service.StatusAsync(Binding(new ProjectFileChoice("appsettings.Development.json", true)), Env, Ct)).Warnings);
    }

    [Fact]
    public async Task PlanPushAsync_DuplicateWithAnIncludedFile_BlocksApply()
    {
        var (service, appSettings) = Create([new("A", "2"), new("Dup", "x")]);
        appSettings.Files["appsettings.json"] = [new("Dup", "y")];

        var plan = await service.PlanPushAsync(Binding(new ProjectFileChoice("appsettings.json", true)), Env, new PushSource.LocalFiles(), Ct);

        Assert.Contains(plan.Warnings, w => w is { Kind: SyncWarningKind.DuplicateLocalKey, Key: "Dup" });
        Assert.Equal([ApplyBlocker.DuplicateLocalKey], ApplyGuard.Check(plan, new()));
    }

    [Fact]
    public async Task StatusAsync_KeyInBothTargetsAndAnIncludedFile_WarnsOnceForTheKey()
    {
        var (service, appSettings) = Create([new("A", "2"), new("Dup", "x")], [new("Dup", SecretText)]);
        appSettings.Files["appsettings.json"] = [new("Dup", "y")];

        var warnings = (await service.StatusAsync(Binding(new ProjectFileChoice("appsettings.json", true)), Env, Ct)).Warnings;

        Assert.All(warnings, w => Assert.Equal("Dup", w.Key));
        Assert.Contains(warnings, w => w.Message.Contains("appsettings.json", StringComparison.Ordinal));
    }
}
