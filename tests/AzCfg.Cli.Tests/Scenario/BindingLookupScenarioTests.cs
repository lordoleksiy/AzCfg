using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Infrastructure.InMemory;

namespace AzCfg.Cli.Tests.Scenario;

/// <summary>
/// 1.4.1: CLI and UI resolve the same binding. The UI keys a binding by the <c>.csproj</c> folder; <c>azcfg pull</c> from the
/// repository root used to bind anew at the root and write other files.
/// </summary>
public sealed class BindingLookupScenarioTests
{
    private const string Store = "https://orders-dev.azconfig.io";

    [Fact]
    public async Task Pull_from_the_repository_root_uses_the_binding_of_the_project_folder()
    {
        var host = new ScenarioHost();
        host.Discovery.AddStore("appcs-orders-dev", Store);
        host.AppConfig.Set(Store, "orders:Api:Url", "https://orders.example");
        Assert.Equal(0, (await host.RunAsync("init", "--yes")).Exit);

        // The binding the UI made for the Orders project (keyed by its folder).
        var projectFolder = Path.GetDirectoryName(host.CsprojPath)!;
        var target = new LocalTargetBinding(LocalTargetKind.UserSecrets, host.CsprojPath, LocalFileFormat.NestedJson);
        await host.State.SaveBindingAsync(new ProjectBinding(projectFolder, "orders", target, target, new Dictionary<string, Uri>()), CancellationToken.None);

        var (exit, _) = await host.RunAsync("pull", "--yes", "--json");

        Assert.Equal(0, exit);
        Assert.Null(host.Binding); // nothing new bound at the root
        Assert.Equal("dev", host.State.Binding(projectFolder)!.ActiveEnvironment);
        Assert.Equal(new Dictionary<string, string> { ["Api:Url"] = "https://orders.example" }, host.Files.Values());
    }
    /// <summary>A project bound under <c>src/App</c> as the UI binds it; the CLI runs from the repository root (1.4.2).</summary>
    private static async Task<(ScenarioHost Host, string Folder)> BoundUnderSrcAppAsync()
    {
        var host = new ScenarioHost();
        host.Discovery.AddStore("appcs-orders-dev", Store);
        Assert.Equal(0, (await host.RunAsync("init", "--yes")).Exit);
        var folder = Path.Combine(host.Repo, "src", "App");
        var csproj = Path.Combine(folder, "App.csproj");
        host.Detector = new FixedProjectDetector(new ProjectInfo(host.Repo, csproj, "App", false, null));
        await Bind(host, folder, csproj, "orders");
        return (host, folder);
    }

    private static Task Bind(ScenarioHost host, string folder, string csproj, string service)
    {
        var target = new LocalTargetBinding(LocalTargetKind.UserSecrets, csproj, LocalFileFormat.NestedJson);
        return host.State.SaveBindingAsync(new ProjectBinding(folder, service, target, target, new Dictionary<string, Uri>()), CancellationToken.None);
    }

    [Fact]
    public async Task Config_get_set_list_from_the_root_see_and_change_the_binding_of_the_project_folder()
    {
        var (host, folder) = await BoundUnderSrcAppAsync();
        await host.State.SaveSnapshotAsync(folder, "dev", new ConfigState(new Dictionary<string, StateItem>()), CancellationToken.None);

        var (getExit, got) = await host.RunAsync("config", "get", "project.service");
        Assert.Equal(0, getExit);
        Assert.Contains("orders", got);
        var (listExit, listed) = await host.RunAsync("config", "list", "--json");
        Assert.Equal(0, listExit);
        Assert.Contains("project.service", listed);

        Assert.Equal(0, (await host.RunAsync("config", "set", "project.service", "payments")).Exit);

        Assert.Null(host.Binding); // no second binding at the root
        Assert.Equal("payments", host.State.Binding(folder)!.Service);
        Assert.Null(host.State.Snapshot(folder, "dev")); // the snapshots of the resolved binding, not of the passed path
    }

    [Fact]
    public async Task Ignore_add_remove_list_from_the_root_change_the_binding_of_the_project_folder()
    {
        var (host, folder) = await BoundUnderSrcAppAsync();

        Assert.Equal(0, (await host.RunAsync("ignore", "add", "Logging:*")).Exit);
        Assert.Null(host.Binding);
        Assert.Contains("Logging:*", host.State.Binding(folder)!.Ignore!);

        var (exit, listed) = await host.RunAsync("ignore", "list", "--json");
        Assert.Equal(0, exit);
        Assert.Contains("Logging:*", listed);

        Assert.Equal(0, (await host.RunAsync("ignore", "remove", "Logging:*")).Exit);
        Assert.Null(host.Binding);
        Assert.DoesNotContain("Logging:*", host.State.Binding(folder)!.Ignore ?? []);
    }

    [Fact]
    public async Task Status_check_from_the_root_uses_the_binding_of_the_project_folder()
    {
        var (host, _) = await BoundUnderSrcAppAsync();
        host.AppConfig.Set(Store, "orders:Timeout", "30");
        var uri = host.Secrets.Add("https://kv-orders-dev.vault.azure.net", "orders--Db--Password", "s3cret!");
        host.AppConfig.SetSecretReference(Store, "orders:Db:Password", uri, null);
        Assert.True(host.Secrets.Remove(uri));

        var (exit, json) = await host.RunAsync("status", "--check", "--json");

        Assert.Equal(1, exit);
        Assert.Contains("deadSecretReference", json); // found only through the binding's service
    }

    [Fact]
    public async Task Two_bound_projects_under_the_root_are_an_ambiguity_error_naming_both()
    {
        var (host, _) = await BoundUnderSrcAppAsync();
        var a = Path.Combine(host.Repo, "src", "A");
        var b = Path.Combine(host.Repo, "src", "B");
        host.Detector = new FixedProjectDetector(
            new ProjectInfo(host.Repo, Path.Combine(a, "A.csproj"), "A", false, null),
            new ProjectInfo(host.Repo, Path.Combine(b, "B.csproj"), "B", false, null));
        await Bind(host, a, Path.Combine(a, "A.csproj"), "alpha");
        await Bind(host, b, Path.Combine(b, "B.csproj"), "beta");

        foreach (var args in new[] { new[] { "config", "list" }, ["ignore", "list"], ["ignore", "add", "X:*"], ["status", "--check"] })
        {
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => host.RunAsync(args));
            Assert.Contains(a, ex.Message);
            Assert.Contains(b, ex.Message);
        }
    }
}
