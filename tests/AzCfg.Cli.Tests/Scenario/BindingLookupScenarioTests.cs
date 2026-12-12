using AzCfg.Core.Model;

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
}
