using AzCfg.Core.Model;

namespace AzCfg.Cli.Tests.Scenario;

/// <summary>
/// Values in the project's tracked <c>appsettings.json</c> (ADR 0017): bind → pull (managed keys only, secrets to user-secrets) →
/// edit → push (unmanaged <c>Logging</c> not pushed unless selected with <c>--key</c>); the canary secret never reaches the file
/// or any <c>--json</c> output. Runs on <see cref="InMemoryAppSettingsTarget"/> (the real patcher is S2d's).
/// </summary>
public sealed class AppSettingsValuesScenarioTests
{
    private const string Store = "https://orders-dev.azconfig.io";
    private const string Canary = "CANARY-appsettings-s3cret";
    private const string Logging = "Logging:LogLevel:Default";

    [Fact]
    public async Task Values_live_in_appsettings_json_managed_keys_only_and_secrets_never_reach_it()
    {
        var host = new ScenarioHost { AppSettings = new InMemoryAppSettingsTarget() };
        host.AppSettings.SetLocal(Logging, "Information");
        host.AppSettings.SetLocal("AllowedHosts", "*");
        host.Discovery.AddStore("appcs-orders-dev", Store);
        host.AppConfig.Set(Store, "orders:Api:Url", "https://api", "Development");
        host.AppConfig.SetSecretReference(Store, "orders:Db:Password", host.Secrets.Add("https://kv-orders-dev.vault.azure.net", "orders--Db--Password", Canary), "Development");
        List<string> outputs = [];

        Assert.Equal(0, (await host.RunAsync("init", "--yes", "--label", "Development")).Exit);
        var (exit, output) = await host.RunAsync("pull", "--yes", "--json");
        Assert.Equal(0, exit);
        outputs.Add(output);
        Assert.Equal(LocalTargetKind.UserSecrets, host.Binding!.ValuesTarget.Kind);

        // Bind values to appsettings.json; secrets stay in user-secrets ('appsettings' is values-only).
        (exit, output) = await host.RunAsync("config", "set", "project.values", "appsettings:Orders", "--json");
        Assert.Equal(0, exit);
        Assert.Equal(new LocalTargetBinding(LocalTargetKind.AppSettings, host.CsprojPath, LocalFileFormat.NestedJson), host.Binding!.ValuesTarget);
        await Assert.ThrowsAsync<ArgumentException>(() => host.RunAsync("config", "set", "project.secrets", "appsettings:Orders"));
        (_, output) = await host.RunAsync("config", "get", "project.values", "--json");
        Assert.Equal($"appsettings:{host.CsprojPath}", ScenarioJson.Parse(output).GetProperty("value").GetString());

        // Pull: managed keys patched in, framework keys untouched, the secret only in user-secrets.
        (exit, output) = await host.RunAsync("pull", "--force", "--json");
        Assert.Equal(0, exit);
        outputs.Add(output);
        Assert.Contains(("trackedFileChanged", "appsettings.json"), ScenarioJson.Warnings(ScenarioJson.Parse(output)));
        Assert.Equal("https://api", host.AppSettings.Local("Api:Url"));
        Assert.Equal("Information", host.AppSettings.Local(Logging));
        Assert.Equal("*", host.AppSettings.Local("AllowedHosts"));
        Assert.Null(host.AppSettings.Local("Db:Password"));
        Assert.Equal(Canary, host.Files.Local("Db:Password"));
        Assert.Null(host.Files.Local("Api:Url"));

        // Edit a managed and an unmanaged key; plan shows only the managed change, Logging is local only.
        host.AppSettings.SetLocal("Api:Url", "https://api-v2");
        host.AppSettings.SetLocal(Logging, "Debug");
        (exit, output) = await host.RunAsync("plan", "--json");
        Assert.Equal(0, exit);
        outputs.Add(output);
        var plan = ScenarioJson.Parse(output);
        Assert.Equal([("update", "service", "Api:Url", "Development", "Development")], ScenarioJson.Changes(plan));
        Assert.Equal(["AllowedHosts", Logging], ScenarioJson.Strings(plan, "localOnly"));

        (_, output) = await host.RunAsync("plan");
        ScenarioOutput.AssertLine(output, "local only, not pushed", "AllowedHosts", Logging);

        // Push: only the managed key reaches Azure.
        (exit, output) = await host.RunAsync("push", "--yes", "--json");
        Assert.Equal(0, exit);
        outputs.Add(output);
        ScenarioJson.AssertApplied(output, 1);
        Assert.Equal("https://api-v2", host.AppConfig.Get(Store, "orders:Api:Url", "Development")!.Text);
        Assert.Empty(host.AppConfig.Copies(Store, "orders:" + Logging));
        Assert.Empty(host.AppConfig.Copies(Store, "orders:AllowedHosts"));

        // An unmanaged key is pushed only when selected.
        (exit, output) = await host.RunAsync("push", "--key", "Logging:*", "--yes", "--json");
        Assert.Equal(0, exit);
        outputs.Add(output);
        ScenarioJson.AssertApplied(output, 1);
        Assert.Equal("Debug", host.AppConfig.Get(Store, "orders:" + Logging, "Development")!.Text);
        Assert.Empty(host.AppConfig.Copies(Store, "orders:AllowedHosts"));

        (exit, output) = await host.RunAsync("pull", "--json");
        Assert.Equal(0, exit);
        outputs.Add(output);

        Assert.DoesNotContain(host.AppSettings.Contents, v => v.Value.Contains(Canary, StringComparison.Ordinal));
        Assert.All(outputs, o => Assert.DoesNotContain(Canary, o, StringComparison.Ordinal));
        Assert.DoesNotContain(Canary, host.State.SnapshotJson(host.Repo, "dev"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Protected_environment_into_the_tracked_file_needs_the_typed_name()
    {
        var host = new ScenarioHost { AppSettings = new InMemoryAppSettingsTarget() };
        host.AppConfig.Set(Store, "orders:Api:Url", "https://dev-api", "Development");
        host.AppConfig.Set(Store, "orders:Api:Url", "https://prod-api", "Production");
        Assert.Equal(0, (await host.RunAsync("init", "--yes", "--mode", "labels", "--store", Store)).Exit);
        Assert.Equal(0, (await host.RunAsync("use", "dev", "--yes", "--json")).Exit);
        Assert.Equal(0, (await host.RunAsync("config", "set", "project.values", "appsettings:Orders")).Exit);
        Assert.Equal(0, (await host.RunAsync("pull", "--force", "--json")).Exit);
        Assert.Equal("https://dev-api", host.AppSettings.Local("Api:Url"));

        var (exit, output) = await host.RunAsync("pull", "--env", "prod", "--force", "--json");
        Assert.Equal(1, exit);
        Assert.Equal("environmentNotConfirmed", ScenarioJson.Parse(output).GetProperty("blockReason").GetString());
        Assert.Equal("https://dev-api", host.AppSettings.Local("Api:Url"));

        (exit, _) = await host.RunAsync("use", "prod", "--confirm", "PROD", "--yes", "--json");
        Assert.Equal(0, exit);
        Assert.Equal("https://prod-api", host.AppSettings.Local("Api:Url"));
        Assert.Equal("prod", host.Binding!.ActiveEnvironment);

        // pull --key into the tracked file of a protected environment needs the typed name too.
        host.AppConfig.Set(Store, "orders:Api:Url", "https://prod-api-v2", "Production");
        (exit, output) = await host.RunAsync("pull", "--key", "Api:*", "--json");
        Assert.Equal(1, exit);
        Assert.Equal("environmentNotConfirmed", ScenarioJson.Parse(output).GetProperty("blockReason").GetString());
        Assert.Equal("https://prod-api", host.AppSettings.Local("Api:Url"));

        (exit, _) = await host.RunAsync("pull", "--key", "Api:*", "--confirm", "prod", "--json");
        Assert.Equal(0, exit);
        Assert.Equal("https://prod-api-v2", host.AppSettings.Local("Api:Url"));
    }

    [Fact]
    public async Task Unpatchable_file_blocks_the_pull_before_any_write()
    {
        var host = new ScenarioHost { AppSettings = new InMemoryAppSettingsTarget() };
        host.Discovery.AddStore("appcs-orders-dev", Store);
        host.AppConfig.Set(Store, "orders:Api:Url", "https://api", "Development");
        Assert.Equal(0, (await host.RunAsync("init", "--yes", "--label", "Development")).Exit);
        Assert.Equal(0, (await host.RunAsync("pull", "--yes", "--json")).Exit);
        Assert.Equal(0, (await host.RunAsync("config", "set", "project.values", "appsettings:Orders#appsettings.Development.json")).Exit);
        host.AppSettings.BlockReason = "a construct the patcher cannot keep";

        var (exit, output) = await host.RunAsync("pull", "--force", "--json");

        Assert.Equal(1, exit);
        var result = ScenarioJson.Parse(output);
        Assert.Equal("targetNotPatchable", result.GetProperty("blockReason").GetString());
        Assert.Equal(0, host.AppSettings.Patches);

        (exit, output) = await host.RunAsync("pull", "--force");
        Assert.Equal(1, exit);
        ScenarioOutput.AssertLine(output, "Pull blocked", "cannot be patched");
    }
}
