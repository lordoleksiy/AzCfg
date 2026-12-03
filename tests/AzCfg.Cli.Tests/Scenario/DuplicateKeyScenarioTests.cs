using System.Text.Json;

namespace AzCfg.Cli.Tests.Scenario;

/// <summary>ADR 0018 D4: a key in both the values and the secrets target never crashes; JSON keeps its shape and push is blocked for that key only.</summary>
public sealed class DuplicateKeyScenarioTests
{
    private const string Store = "https://orders-dev.azconfig.io";

    [Theory]
    [InlineData("plan")]
    [InlineData("push")]
    [InlineData("status")]
    public async Task Duplicate_key_adds_a_warning_and_keeps_every_other_json_property(string command)
    {
        var plain = await SecretsOnPushScenarioTests.BoundHostAsync();
        var duplicated = await SecretsOnPushScenarioTests.BoundHostAsync();
        plain.AppSettings!.SetLocal("Api:Url", "https://api-v2");
        duplicated.AppSettings!.SetLocal("Api:Url", "https://api-v2");
        duplicated.Files.SetLocal("Api:Url", "https://api-v3");
        string[] args = command == "push" ? [command, "--yes", "--json"] : [command, "--json"];

        var (_, withoutDuplicate) = await plain.RunAsync(args);
        var (exit, withDuplicate) = await duplicated.RunAsync(args);

        var root = ScenarioJson.Parse(withDuplicate);
        if (command == "push")
        {
            // Refused like other blockers: exit 1, the plan is printed, nothing is written.
            Assert.Equal(1, exit);
            Assert.Equal("https://api", duplicated.AppConfig.Get(Store, "orders:Api:Url", "Development")!.Text);
            Assert.Contains(("duplicateLocalKey", "Api:Url"), ScenarioJson.Warnings(root));
            return;
        }

        Assert.Equal(0, exit);
        var source = ScenarioJson.Parse(withoutDuplicate);
        var (actual, expected) = command == "status"
            ? (root.GetProperty("summary"), source.GetProperty("summary"))
            : (root, source);
        Assert.Contains(("duplicateLocalKey", "Api:Url"), ScenarioJson.Warnings(actual));
        Assert.Equal(PropertyNames(expected), PropertyNames(actual));
        Assert.Equal(PropertyNames(source), PropertyNames(root));
    }

    [Fact]
    public async Task Push_restricted_to_another_key_is_not_blocked_by_the_duplicate()
    {
        var host = await SecretsOnPushScenarioTests.BoundHostAsync();
        host.AppSettings!.SetLocal("Api:Url", "https://api-v2");
        host.Files.SetLocal("Api:Url", "https://api-v3");
        host.AppSettings.SetLocal("Timeout", "30");

        var (exit, output) = await host.RunAsync("push", "--key", "Timeout", "--yes", "--json");

        Assert.Equal(0, exit);
        ScenarioJson.AssertApplied(output, 1);
        Assert.Equal("30", host.AppConfig.Get(Store, "orders:Timeout", "Development")!.Text);
    }

    private static string[] PropertyNames(JsonElement element) =>
        [.. element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)];
}
