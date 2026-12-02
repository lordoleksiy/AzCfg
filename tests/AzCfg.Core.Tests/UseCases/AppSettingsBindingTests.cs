using AzCfg.Core.Abstractions;
using AzCfg.Core.Environments;
using AzCfg.Core.Manifest;
using AzCfg.Core.Model;
using AzCfg.Core.Tests.Fakes;
using AzCfg.Core.UseCases;

namespace AzCfg.Core.Tests.UseCases;

/// <summary>
/// Binding a tracked <c>appsettings*.json</c> values target (ADR 0017 D1): values only, never git-ignored, the
/// <c>&lt;target&gt;:&lt;project&gt;#&lt;file&gt;</c> syntax of <c>config project.*</c> and the <c>file</c> field of <c>azcfg.json</c>.
/// </summary>
public sealed class AppSettingsBindingTests
{
    private const string Repo = "/repo";
    private const string Web = "/repo/Web/Web.csproj";

    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly string ManifestPath = Path.Combine(Repo, IProjectManifestStore.FileName);
    private static readonly LocalTargetBinding AppSettings = new(LocalTargetKind.AppSettings, Web, LocalFileFormat.NestedJson);
    private static readonly LocalTargetBinding DevAppSettings = new(LocalTargetKind.AppSettings, Web, LocalFileFormat.NestedJson, "appsettings.Development.json");
    private static readonly LocalTargetBinding UserSecrets = new(LocalTargetKind.UserSecrets, Web, LocalFileFormat.NestedJson);
    private static readonly LocalTargetBinding Local = new(LocalTargetKind.AppSettingsLocal, Web, LocalFileFormat.NestedJson);
    private static readonly UserProfile Profile = new([new("dev", new Uri("https://dev.azconfig.io"), null, false)]);

    private static ProjectBinding Bound(LocalTargetBinding? values = null) =>
        new(Repo, "web", values ?? Local, UserSecrets, new Dictionary<string, Uri>(), "dev");

    private static FakeLocalTarget[] Targets(bool gitIgnoreSafe = false) =>
    [
        new(LocalTargetKind.UserSecrets),
        new(LocalTargetKind.AppSettingsLocal),
        new(LocalTargetKind.AppSettings, isSafeForSecrets: gitIgnoreSafe),
    ];

    private static (ProjectService Service, FakeUserStateStore State, FakeLocalTarget[] Targets) Projects(
        ProjectBinding? binding = null, ProjectManifest? manifest = null, bool gitIgnore = false, bool appSettingsClaimsSafe = false)
    {
        var state = new FakeUserStateStore { Profile = Profile with { GitIgnoreLocalFiles = gitIgnore }, Binding = binding };
        var manifests = new FakeProjectManifestStore();
        if (manifest is not null)
        {
            manifests.Files[ManifestPath] = manifest;
        }

        var targets = Targets(appSettingsClaimsSafe);
        var detector = new FakeProjectDetector(new ProjectInfo(Repo, Web, "Web", false, null));
        var store = new FakeConfigStore(new() { ["dev"] = ["web"] });
        return (new(state, detector, store, new SeparateStoresResolver(), targets, manifests), state, targets);
    }

    private static (ProjectSettingsService Service, FakeUserStateStore State, FakeProjectManifestStore Manifests, FakeLocalTarget[] Targets) Settings(
        ProjectBinding binding, ProjectManifest? manifest = null, bool gitIgnore = false)
    {
        var state = new FakeUserStateStore { Profile = Profile with { GitIgnoreLocalFiles = gitIgnore }, Binding = binding };
        var manifests = new FakeProjectManifestStore();
        if (manifest is not null)
        {
            manifests.Files[ManifestPath] = manifest;
        }

        var targets = Targets();
        return (new(state, new FakeProjectDetector(new ProjectInfo(Repo, Web, "Web", false, null)), targets, manifests), state, manifests, targets);
    }

    [Fact]
    public async Task BindAsync_AppSettingsAsSecretsTarget_IsRejectedEvenWhenTheTargetClaimsSafe()
    {
        var (service, state, _) = Projects(appSettingsClaimsSafe: true);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.BindAsync(Repo, "web", AppSettings, AppSettings, Ct));

        Assert.Null(state.Binding);
    }

    [Fact]
    public async Task BindAsync_AppSettingsValues_GitIgnoreMode_NeverGitIgnoresTheTrackedFile()
    {
        var (service, state, targets) = Projects(gitIgnore: true);

        await service.BindAsync(Repo, "web", AppSettings, UserSecrets, Ct);

        Assert.Empty(targets[2].EnsureGitIgnoredCalls);
        Assert.Equal(AppSettings, state.Binding!.ValuesTarget);
    }

    [Fact]
    public async Task ResolveAsync_GitIgnoreMode_AppSettingsOptionStaysUnsafeForSecrets()
    {
        var (service, _, _) = Projects(gitIgnore: true);

        var resolution = await service.ResolveAsync(Repo, Ct);

        Assert.False(Assert.Single(resolution.TargetOptions, o => o.Target.Kind == LocalTargetKind.AppSettings).IsSafeForSecrets);
        Assert.True(Assert.Single(resolution.TargetOptions, o => o.Target.Kind == LocalTargetKind.AppSettingsLocal).IsSafeForSecrets);
    }

    [Fact]
    public async Task ResolveAsync_ManifestWithFile_BindsTheFile()
    {
        var manifest = new ProjectManifest(1, "web", new("appsettings", "Web", "appsettings.Development.json"), new("user-secrets", "Web"), null);
        var (service, state, _) = Projects(manifest: manifest);

        var resolution = await service.ResolveAsync(Repo, Ct);

        Assert.Equal(DevAppSettings, resolution.Existing!.ValuesTarget);
        Assert.Equal(DevAppSettings, state.Binding!.ValuesTarget);
    }

    [Fact]
    public async Task ResolveAsync_ManifestFileChanged_RebindsTheTarget()
    {
        var manifest = new ProjectManifest(1, "web", new("appsettings", "Web/Web.csproj", "appsettings.Development.json"), new("user-secrets", "Web/Web.csproj"), null);
        var (service, state, _) = Projects(Bound(AppSettings), manifest);

        await service.ResolveAsync(Repo, Ct);

        Assert.Equal("appsettings.Development.json", state.Binding!.ValuesTarget.FileName);
    }

    [Fact]
    public async Task ResolveAsync_ManifestSameFileInAnotherCase_KeepsTheBinding()
    {
        var manifest = new ProjectManifest(1, "web", new("appsettings", "Web/Web.csproj", "APPSETTINGS.json"), new("user-secrets", "Web/Web.csproj"), null);
        var bound = Bound(AppSettings);
        var (service, state, _) = Projects(bound, manifest);

        var resolution = await service.ResolveAsync(Repo, Ct);

        Assert.Same(bound, resolution.Existing);
        Assert.Same(bound, state.Binding);
    }

    [Theory]
    [InlineData("user-secrets", "secrets.json", "values.file")]
    [InlineData("appsettings", "foo.json", "values.file")]
    public async Task ResolveAsync_ManifestWithInvalidFile_NamesTheManifestAndField(string target, string file, string field)
    {
        var manifest = new ProjectManifest(1, "web", new(target, "Web/Web.csproj", file), new("user-secrets", "Web/Web.csproj"), null);
        var bound = Bound();
        var (service, state, _) = Projects(bound, manifest);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ResolveAsync(Repo, Ct));

        Assert.Contains(ManifestPath, error.Message, StringComparison.Ordinal);
        Assert.Contains(field, error.Message, StringComparison.Ordinal);
        Assert.Same(bound, state.Binding);
    }

    [Fact]
    public async Task ResolveAsync_ManifestWithAppSettingsSecrets_NamesTheManifestAndField()
    {
        var manifest = new ProjectManifest(1, "web", new("appsettings", "Web/Web.csproj"), new("appsettings", "Web/Web.csproj"), null);
        var (service, state, _) = Projects(null, manifest);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ResolveAsync(Repo, Ct));

        Assert.Contains(ManifestPath, error.Message, StringComparison.Ordinal);
        Assert.Contains("secrets.target", error.Message, StringComparison.Ordinal);
        Assert.Null(state.Binding);
    }

    [Fact]
    public async Task SetValues_ProjectPathContainingHash_IsNotSplit()
    {
        var path = "/repo/C#Web/Web.csproj";
        var state = new FakeUserStateStore { Profile = Profile, Binding = Bound() };
        var service = new ProjectSettingsService(
            state, new FakeProjectDetector(new ProjectInfo(Repo, path, "Web", false, null)), Targets(), new FakeProjectManifestStore());

        await service.SetAsync(Repo, ProjectSettingKeys.Values, "appsettings:C#Web", Ct);
        Assert.Equal((path, (string?)null), (state.Binding!.ValuesTarget.ProjectPath, state.Binding.ValuesTarget.FileName));

        await service.SetAsync(Repo, ProjectSettingKeys.Values, "appsettings:C#Web#appsettings.Development.json", Ct);
        Assert.Equal((path, "appsettings.Development.json"), (state.Binding!.ValuesTarget.ProjectPath, state.Binding.ValuesTarget.FileName));
    }

    [Theory]
    [InlineData("appsettings:Web/Web.csproj", null)]
    [InlineData("appsettings:Web#appsettings.Development.json", "appsettings.Development.json")]
    [InlineData("appsettings#appsettings.Staging.json", "appsettings.Staging.json")]
    public async Task SetValues_AppSettings_ParsesTheOptionalFile(string value, string? file)
    {
        var (service, state, _, _) = Settings(Bound());

        var setting = await service.SetAsync(Repo, ProjectSettingKeys.Values, value, Ct);

        var target = state.Binding!.ValuesTarget;
        Assert.Equal((LocalTargetKind.AppSettings, Web, file), (target.Kind, target.ProjectPath, target.FileName));
        Assert.Equal(file is null ? $"appsettings:{Web}" : $"appsettings:{Web}#{file}", setting.Value);
    }

    [Fact]
    public async Task SetValues_AppSettingsLocalWithCustomFile_IsBound()
    {
        var (service, state, _, _) = Settings(Bound(AppSettings));

        await service.SetAsync(Repo, ProjectSettingKeys.Values, "appsettings-local:Web#appsettings.mine.json", Ct);

        Assert.Equal(new LocalTargetBinding(LocalTargetKind.AppSettingsLocal, Web, LocalFileFormat.NestedJson, "appsettings.mine.json"), state.Binding!.ValuesTarget);
    }

    [Theory]
    [InlineData("appsettings:Web#appsettings.local.json")]
    [InlineData("appsettings:Web#other.json")]
    [InlineData("appsettings:Web#sub/appsettings.json")]
    [InlineData("user-secrets:Web#secrets.json")]
    [InlineData("appsettings:Web#")]
    public async Task SetValues_InvalidFile_IsRejectedAndNothingSaved(string value)
    {
        var bound = Bound();
        var (service, state, _, _) = Settings(bound);

        var error = await Assert.ThrowsAsync<ArgumentException>(() => service.SetAsync(Repo, ProjectSettingKeys.Values, value, Ct));

        Assert.Contains(ProjectSettingKeys.Values, error.Message, StringComparison.Ordinal);
        Assert.Same(bound, state.Binding);
    }

    [Fact]
    public async Task SetSecrets_AppSettings_IsRejectedAsValuesOnly()
    {
        var bound = Bound();
        var (service, state, _, _) = Settings(bound);

        var error = await Assert.ThrowsAsync<ArgumentException>(() => service.SetAsync(Repo, ProjectSettingKeys.Secrets, "appsettings:Web", Ct));

        Assert.Contains("values-only", error.Message, StringComparison.Ordinal);
        Assert.Same(bound, state.Binding);
    }

    [Fact]
    public async Task SetValues_AppSettings_GitIgnoreMode_NeverGitIgnoresTheTrackedFile()
    {
        var (service, _, _, targets) = Settings(Bound(), gitIgnore: true);

        await service.SetAsync(Repo, ProjectSettingKeys.Values, "appsettings:Web", Ct);

        Assert.Empty(targets[2].EnsureGitIgnoredCalls);
    }

    [Fact]
    public async Task SetValues_Shared_WritesTheFileToTheManifest()
    {
        var manifest = new ProjectManifest(1, "web", new("appsettings-local", "Web/Web.csproj"), new("user-secrets", "Web/Web.csproj"), null);
        var (service, _, manifests, _) = Settings(Bound(), manifest);

        await service.SetAsync(Repo, ProjectSettingKeys.Values, "appsettings:Web#appsettings.Development.json", Ct);

        Assert.Equal(new ManifestTarget("appsettings", "Web/Web.csproj", "appsettings.Development.json"), Assert.Single(manifests.Saved).Manifest.Values);
    }

    [Fact]
    public async Task SetShared_BindingWithFile_WritesTheFileField()
    {
        var (service, _, manifests, _) = Settings(Bound(DevAppSettings));

        await service.SetAsync(Repo, ProjectSettingKeys.Shared, "true", Ct);

        var saved = Assert.Single(manifests.Saved).Manifest;
        Assert.Equal(new ManifestTarget("appsettings", "Web/Web.csproj", "appsettings.Development.json"), saved.Values);
        Assert.Null(saved.Secrets.File);
    }

    [Fact]
    public async Task Get_ShowsTheFileOfTheValuesTarget()
    {
        var (service, _, _, _) = Settings(Bound(DevAppSettings));

        var setting = await service.GetAsync(Repo, ProjectSettingKeys.Values, Ct);

        Assert.Equal($"appsettings:{Web}#appsettings.Development.json", setting.Value);
    }
}
