using System.Text.Json;
using AzCfg.Core.Model;

namespace AzCfg.Cli.Tests.Scenario;

/// <summary>
/// ADR 0020 D3: a key shared by a file the user included in the project file set (<c>ProjectBinding.FileSet</c>) and the values
/// target is a same-layer duplicate: a warning (additive in <c>--json</c>) and a push blocker; an <c>appsettings.{Env}.json</c>
/// override is not. Without an override the commands behave as before.
/// </summary>
public sealed class IncludedFileDuplicateScenarioTests
{
    private const string Store = "https://orders-dev.azconfig.io";

    private static async Task<ScenarioHost> HostAsync()
    {
        var host = new ScenarioHost { AppSettings = new InMemoryAppSettingsTarget() };
        host.Discovery.AddStore("appcs-orders-dev", Store);
        host.AppConfig.Set(Store, "orders:Api:Url", "https://api", "Development");
        Assert.Equal(0, (await host.RunAsync("init", "--yes", "--label", "Development")).Exit);
        Assert.Equal(0, (await host.RunAsync("pull", "--yes", "--json")).Exit);
        host.Files.SetLocal("Api:Url", "https://api-v2");
        host.AppSettings!.SetLocal("Api:Url", "https://api-v3");
        return host;
    }

    private static Task IncludeAsync(ScenarioHost host, params string[] files) =>
        host.State.SaveBindingAsync(host.Binding! with { FileSet = [.. files.Select(f => new ProjectFileChoice(f, true))] }, default);

    private static string[] PropertyNames(JsonElement element) =>
        [.. element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)];

    [Fact]
    public async Task Without_a_file_set_override_nothing_changes()
    {
        var host = await HostAsync();

        var (exit, output) = await host.RunAsync("plan", "--json");

        Assert.Equal(0, exit);
        Assert.DoesNotContain(("duplicateLocalKey", "Api:Url"), ScenarioJson.Warnings(ScenarioJson.Parse(output)));
    }

    [Fact]
    public async Task Included_file_duplicate_adds_a_warning_keeps_the_json_shape_and_blocks_push()
    {
        var host = await HostAsync();
        var (_, before) = await host.RunAsync("plan", "--json");
        await IncludeAsync(host, "appsettings.json");

        var (exit, after) = await host.RunAsync("plan", "--json");
        Assert.Equal(0, exit);
        Assert.Contains(("duplicateLocalKey", "Api:Url"), ScenarioJson.Warnings(ScenarioJson.Parse(after)));
        Assert.Equal(PropertyNames(ScenarioJson.Parse(before)), PropertyNames(ScenarioJson.Parse(after)));

        (exit, var pushed) = await host.RunAsync("push", "--yes", "--json");
        Assert.Equal(1, exit);
        Assert.Contains(("duplicateLocalKey", "Api:Url"), ScenarioJson.Warnings(ScenarioJson.Parse(pushed)));
        Assert.Equal("https://api", host.AppConfig.Get(Store, "orders:Api:Url", "Development")!.Text);
    }

    [Fact]
    public async Task Environment_override_file_is_not_a_duplicate_and_push_proceeds()
    {
        var host = await HostAsync();
        await IncludeAsync(host, "appsettings.Development.json");

        var (exit, output) = await host.RunAsync("push", "--yes", "--json");

        Assert.Equal(0, exit);
        ScenarioJson.AssertApplied(output, 1);
        Assert.Equal("https://api-v2", host.AppConfig.Get(Store, "orders:Api:Url", "Development")!.Text);
    }
}
