using AzCfg.Core.Environments;
using AzCfg.Core.Model;
using AzCfg.Core.Tests.Fakes;
using AzCfg.Core.UseCases;

namespace AzCfg.Core.Tests.UseCases;

/// <summary>
/// One binding lookup for CLI and UI (1.4.1): <see cref="ProjectService.ResolveAsync"/> finds the binding the UI keyed by the
/// project folder, also when the CLI runs from the repository root.
/// </summary>
public sealed class ProjectServiceBindingLookupTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private static ProjectInfo Project(string csproj) => new("/repo", csproj, Path.GetFileNameWithoutExtension(csproj), false, null);

    private static ProjectBinding Bound(string key, string csproj, string service = "api") =>
        new(key, service,
            new LocalTargetBinding(LocalTargetKind.AppSettingsLocal, csproj, LocalFileFormat.NestedJson),
            new LocalTargetBinding(LocalTargetKind.UserSecrets, csproj, LocalFileFormat.NestedJson),
            new Dictionary<string, Uri>());

    private static ProjectService Create(FakeUserStateStore state, params ProjectInfo[] projects)
    {
        state.Profile ??= new UserProfile([new ConfigEnvironment("dev", new Uri("https://dev.azconfig.io"), null, false)]);
        return new(state, new FakeProjectDetector(projects), new FakeConfigStore(new() { ["dev"] = ["api"] }),
            new SeparateStoresResolver(), [new FakeLocalTarget(LocalTargetKind.UserSecrets)], new FakeProjectManifestStore());
    }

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
    public async Task FromTheRepositoryRoot_FindsTheBindingKeyedByTheProjectFolder()
    {
        // The UI keys a binding by the .csproj folder; 'azcfg pull' from the root used to bind anew and write other files.
        var binding = Bound("/repo/src/Api", "/repo/src/Api/Api.csproj");
        var service = Create(State(binding), Project("/repo/src/Api/Api.csproj"));

        var result = await service.ResolveAsync("/repo", Ct);

        Assert.Same(binding, result.Existing);
    }

    [Fact]
    public async Task FromAProjectFolder_FindsAnAncestorBindingPointingAtItsProject()
    {
        var binding = Bound("/repo", "/repo/src/Api/Api.csproj");
        var service = Create(State(binding), Project("/repo/src/Api/Api.csproj"));

        var result = await service.ResolveAsync("/repo/src/Api", Ct);

        Assert.Same(binding, result.Existing);
    }

    [Fact]
    public async Task AncestorBinding_ComparesPathsNormalised()
    {
        var binding = Bound("/repo", "/repo/src/x/../Api/./Api.csproj");
        var service = Create(State(binding), Project("/repo/src/Api/Api.csproj"));

        var result = await service.ResolveAsync("/repo/src/Api/", Ct);

        Assert.Same(binding, result.Existing);
    }

    [Fact]
    public async Task AncestorBindingOfAnotherProject_IsNotUsed()
    {
        var other = Bound("/repo", "/repo/src/Orders/Orders.csproj", "orders");
        var service = Create(State(other), Project("/repo/src/Api/Api.csproj"), Project("/repo/src/Orders/Orders.csproj"));

        var result = await service.ResolveAsync("/repo/src/Api", Ct);

        Assert.Null(result.Existing);
        Assert.NotEmpty(result.TargetOptions);
    }

    [Fact]
    public async Task ProjectFolder_IsNotBoundThroughANestedProject()
    {
        var nested = Bound("/repo/Api/Tools", "/repo/Api/Tools/Tools.csproj", "tools");
        var service = Create(State(nested), Project("/repo/Api/Api.csproj"), Project("/repo/Api/Tools/Tools.csproj"));

        var result = await service.ResolveAsync("/repo/Api", Ct);

        Assert.Null(result.Existing);
    }

    [Fact]
    public async Task FromAFolderWithSeveralBoundProjects_FailsNamingThem()
    {
        var api = Bound("/repo/src/Api", "/repo/src/Api/Api.csproj");
        var orders = Bound("/repo/src/Orders", "/repo/src/Orders/Orders.csproj", "orders");
        var service = Create(State(api, orders), Project("/repo/src/Api/Api.csproj"), Project("/repo/src/Orders/Orders.csproj"));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ResolveAsync("/repo", Ct));

        Assert.Contains(Path.GetFullPath("/repo/src/Api"), error.Message, StringComparison.Ordinal);
        Assert.Contains(Path.GetFullPath("/repo/src/Orders"), error.Message, StringComparison.Ordinal);
        Assert.Contains("--project", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OneBindingForTwoProjectsUnderTheRoot_IsUsed()
    {
        // A root binding (an earlier root pull) whose values and secrets point at two projects is one binding, not ambiguous.
        var binding = Bound("/repo", "/repo/src/Api/Api.csproj") with
        {
            SecretsTarget = new LocalTargetBinding(LocalTargetKind.UserSecrets, "/repo/src/Worker/Worker.csproj", LocalFileFormat.NestedJson),
        };
        var service = Create(State(binding), Project("/repo/src/Api/Api.csproj"), Project("/repo/src/Worker/Worker.csproj"));

        var result = await service.ResolveAsync("/repo/src", Ct);

        Assert.Same(binding, result.Existing);
    }

    [Fact]
    public async Task OwnBinding_WinsOverProjectsUnderTheFolder()
    {
        var own = Bound("/repo", "/repo/src/Api/Api.csproj", "root");
        var nested = Bound("/repo/src/Api", "/repo/src/Api/Api.csproj");
        var service = Create(State(own, nested), Project("/repo/src/Api/Api.csproj"));

        var result = await service.ResolveAsync("/repo", Ct);

        Assert.Same(own, result.Existing);
    }

    [Fact]
    public async Task FindForProject_UsesTheOwnFolderFirst_ThenAnAncestorUpToTheRoot()
    {
        var own = Bound("/w/src/Api", "/w/src/Api/Api.csproj", "own");
        var ancestor = Bound("/w", "/w/src/Api/Api.csproj", "ancestor");

        Assert.Same(own, await BindingLookup.FindForProjectAsync(State(own, ancestor), "/w/src/Api/Api.csproj", "/w", Ct));
        Assert.Same(ancestor, await BindingLookup.FindForProjectAsync(State(ancestor), "/w/src/Api/Api.csproj", "/w", Ct));
        Assert.Null(await BindingLookup.FindForProjectAsync(State(ancestor), "/w/src/Api/Api.csproj", "/w/src", Ct));
    }
}
