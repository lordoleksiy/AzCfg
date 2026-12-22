using AzCfg.Core.Model;
using AzCfg.Core.Tests.Fakes;
using AzCfg.Core.UseCases;

namespace AzCfg.Core.Tests.UseCases;

/// <summary>ADR 0013 amendment 3: <see cref="BindingLookup"/> resolves what a user passes as <c>--project</c> and reloads a resolved binding.</summary>
public sealed class BindingLookupResolverTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private static ProjectInfo Project(string csproj) => new("/repo", csproj, Path.GetFileNameWithoutExtension(csproj), false, null);

    private static ProjectBinding Bound(string key, string csproj, string service = "api") =>
        new(key, service,
            new LocalTargetBinding(LocalTargetKind.AppSettingsLocal, csproj, LocalFileFormat.NestedJson),
            new LocalTargetBinding(LocalTargetKind.UserSecrets, csproj, LocalFileFormat.NestedJson),
            new Dictionary<string, Uri>());

    private static FakeUserStateStore State(params ProjectBinding[] bindings)
    {
        var state = new FakeUserStateStore();
        foreach (var binding in bindings)
        {
            state.Bindings[Path.GetFullPath(binding.RepoPath)] = binding;
        }

        return state;
    }

    [Fact]
    public async Task FindForPath_Folder_OwnBindingWins()
    {
        var own = Bound("/repo", "/repo/src/Api/Api.csproj");
        var state = State(own, Bound("/repo/src/Api", "/repo/src/Api/Api.csproj", "other"));

        var found = await BindingLookup.FindForPathAsync(state, new FakeProjectDetector(Project("/repo/src/Api/Api.csproj")), "/repo", Ct);

        Assert.Same(own, found);
    }

    [Fact]
    public async Task FindForPath_Folder_TakesTheBindingOfTheOneBoundProjectUnderIt()
    {
        var binding = Bound("/repo/src/App", "/repo/src/App/App.csproj");

        var found = await BindingLookup.FindForPathAsync(State(binding), new FakeProjectDetector(Project("/repo/src/App/App.csproj")), "/repo", Ct);

        Assert.Same(binding, found);
        Assert.Equal(Path.GetFullPath("/repo/src/App"), Path.GetFullPath(found!.RepoPath));
    }

    [Fact]
    public async Task FindForPath_CsprojFile_FindsTheBindingOfItsFolder()
    {
        var binding = Bound("/repo/src/App", "/repo/src/App/App.csproj");

        var found = await BindingLookup.FindForPathAsync(State(binding), new FakeProjectDetector(), "/repo/src/App/App.csproj", Ct);

        Assert.Same(binding, found);
    }

    [Fact]
    public async Task FindForPath_CsprojFile_FindsAnAncestorBindingPointingAtIt()
    {
        var binding = Bound("/repo", "/repo/src/App/App.csproj");

        var found = await BindingLookup.FindForPathAsync(State(binding), new FakeProjectDetector(), "/repo/src/App/App.csproj", Ct);

        Assert.Same(binding, found);
    }

    [Fact]
    public async Task FindForPath_NothingBound_IsNull()
    {
        var found = await BindingLookup.FindForPathAsync(State(), new FakeProjectDetector(Project("/repo/src/App/App.csproj")), "/repo", Ct);

        Assert.Null(found);
    }

    [Fact]
    public async Task FindForPath_SeveralBoundProjects_NamesBothFolders()
    {
        var state = State(Bound("/repo/src/A", "/repo/src/A/A.csproj", "alpha"), Bound("/repo/src/B", "/repo/src/B/B.csproj", "beta"));
        var detector = new FakeProjectDetector(Project("/repo/src/A/A.csproj"), Project("/repo/src/B/B.csproj"));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => BindingLookup.FindForPathAsync(state, detector, "/repo", Ct));

        Assert.Contains(Path.GetFullPath("/repo/src/A"), ex.Message);
        Assert.Contains(Path.GetFullPath("/repo/src/B"), ex.Message);
    }

    [Fact]
    public async Task Reload_ReturnsTheCurrentStoredBindingByRepoPath()
    {
        var stale = Bound("/repo/src/App", "/repo/src/App/App.csproj");
        var state = State(stale with { Service = "renamed" });

        var current = await BindingLookup.ReloadAsync(state, stale, Ct);

        Assert.Equal("renamed", current!.Service);
    }

    [Fact]
    public async Task Reload_ABindingThatIsGone_IsNull()
    {
        Assert.Null(await BindingLookup.ReloadAsync(State(), Bound("/repo/src/App", "/repo/src/App/App.csproj"), Ct));
    }
}
