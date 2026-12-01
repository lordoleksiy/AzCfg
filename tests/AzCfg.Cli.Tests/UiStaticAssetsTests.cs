using System.Text.Json;
using AzCfg.Cli;

namespace AzCfg.Cli.Tests;

public sealed class UiStaticAssetsTests
{
    /// <summary>
    /// ADR 0016: under <c>azcfg ui</c> the application name is the Cli assembly, and Blazor reads the JS initializers from
    /// <c>&lt;ApplicationName&gt;.modules.json</c>. Without that route the Fluent UI scripts never load (blank page).
    /// </summary>
    [Fact]
    public void Static_asset_manifest_of_the_tool_serves_the_js_module_manifest_of_its_assembly()
    {
        var app = typeof(CliApp).Assembly.GetName().Name;
        var path = Path.Combine(AppContext.BaseDirectory, $"{app}.staticwebassets.endpoints.json");

        using var manifest = JsonDocument.Parse(File.ReadAllText(path));
        var routes = manifest.RootElement.GetProperty("Endpoints").EnumerateArray()
            .Select(e => e.GetProperty("Route").GetString());

        Assert.Contains($"{app}.modules.json", routes);
    }
}
