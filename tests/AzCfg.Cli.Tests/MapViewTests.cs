using AzCfg.Cli.Commands;
using AzCfg.Core.Health;
using AzCfg.Core.Map;
using Spectre.Console;

namespace AzCfg.Cli.Tests;

public sealed class MapViewTests
{
    [Fact]
    public void A_secret_that_two_environments_share_is_marked_and_the_mark_is_explained()
    {
        var shared = new MapCell(MapRelation.Same) { IsSecret = true, SecretName = "orders--Db--Password", SameSecret = true };
        var other = new MapCell(MapRelation.Different) { IsSecret = true, SecretName = "orders--Smtp--Password" };
        var map = new EnvironmentMap(
            [new("dev", false, false, EnvironmentAccess.Ok), new("stage", false, false, EnvironmentAccess.Ok)],
            [new("orders", false, null, [new("Db:Password", [shared, shared], false, false, false), new("Smtp:Password", [other, other], false, true, false)])]);
        var writer = new StringWriter();
        var console = AnsiConsole.Create(new() { Out = new AnsiConsoleOutput(writer), Ansi = AnsiSupport.No, ColorSystem = ColorSystemSupport.NoColors });
        console.Profile.Width = 200;

        MapView.Render(console, MapView.Shown(map, same: true), 2);

        var output = writer.ToString();
        Assert.Contains("≡ (secret orders--Db--Password)", output);
        Assert.Contains("≠ (secret orders--Smtp--Password)", output);
        Assert.DoesNotContain("≡ (secret orders--Smtp", output);
        Assert.Contains("same secret", output);
    }
}
