using System.Text.Json;
using AzCfg.Core.Model;
using AzCfg.Infrastructure.Local;

namespace AzCfg.Cli.Tests.Scenario;

/// <summary>
/// ADR 0014 amendment 2 end to end: a Functions project (service <c>orders</c>, <c>local.settings.json</c>) with two App Service
/// remotes <c>app1</c> and <c>app2</c> for <c>dev</c>. Bind the remotes, find migration candidates, classify with <c>diff dev@app1 dev</c>,
/// promote into App Configuration (step 1), remove the migrated keys from the app (step 2), pull from the remote. Platform keys are never
/// touched and the canary Key Vault secret never reaches any output, snapshot or local file.
/// </summary>
public sealed class RemoteMigrationScenarioTests : IDisposable
{
    private const string Store = "https://orders-dev.azconfig.io";
    private const string Vault = "https://kv.vault.azure.net";
    private const string Canary = "CANARY-remote-migration-s3cret";
    private const string Ref1 = "@Microsoft.KeyVault(SecretUri=https://kv.vault.azure.net/secrets/db)";
    private const string Ref2 = "@Microsoft.KeyVault(SecretUri=https://kv.vault.azure.net/secrets/db2)";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "azcfg-scenario-remote", Guid.NewGuid().ToString("N"));
    private readonly List<string> _outputs = [];

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private async Task<(int Exit, string Output)> Run(ScenarioHost host, params string[] args)
    {
        var result = await host.RunAsync(args);
        _outputs.Add(result.Output);
        return result;
    }

    private (ScenarioHost Host, string App1, string App2, string LocalSettings) Arrange()
    {
        var host = new ScenarioHost(null, _root);
        host.Detector = new(new ProjectInfo(host.Repo, host.CsprojPath, "Orders", true, null));
        host.ExtraTargets.Add(new LocalSettingsTarget());
        Directory.CreateDirectory(Path.GetDirectoryName(host.CsprojPath)!);
        // local.settings.json holds secrets: the real target requires a git-ignored file in a real repository.
        using (var git = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("git", ["init", "-q", _root]) { RedirectStandardOutput = true, RedirectStandardError = true })!)
        {
            git.WaitForExit();
        }

        File.WriteAllText(Path.Combine(_root, ".gitignore"), "local.settings.json\n");
        host.Discovery.AddStore("appcs-orders-dev", Store);
        host.Secrets.Add(Vault, "db", Canary);
        host.Secrets.Add(Vault, "db2", Canary);
        host.AppConfig.Set(Store, "orders:Existing", "1", "Development");

        var app1 = host.Discovery.AddApp("orders-app1", "orders-app1.azurewebsites.net");
        var app2 = host.Discovery.AddApp("orders-app2", "orders-app2.azurewebsites.net");
        host.RemoteSettings.Seed(app1, new Dictionary<string, string>
        {
            ["Shared__Mode"] = "blue",
            ["Common:Region"] = "westeurope",
            ["WEBSITE_RUN_FROM_PACKAGE"] = "1",
            ["AzureWebJobsStorage"] = "UseDevelopmentStorage=true",
            ["Db__Password"] = Ref1,
        });
        host.RemoteSettings.Seed(app2, new Dictionary<string, string>
        {
            ["Shared__Mode"] = "green",
            ["Common:Region"] = "westeurope",
            ["WEBSITE_RUN_FROM_PACKAGE"] = "1",
            ["AzureWebJobsStorage"] = "UseDevelopmentStorage=true",
            ["Db__Password"] = Ref2,
        });
        return (host, app1, app2, Path.Combine(Path.GetDirectoryName(host.CsprojPath)!, "local.settings.json"));
    }

    private static string? Class(JsonElement proposal, string key) =>
        proposal.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("key").GetString() == key && i.GetProperty("remote").GetString() == "app1").GetProperty("classification").GetString();

    [Fact]
    public async Task Remote_to_App_Configuration_migration_workflow()
    {
        var (host, app1, app2, localSettings) = Arrange();
        var existingSeeded = host.AppConfig.Get(Store, "orders:Existing", "Development");

        Assert.Equal(0, (await Run(host, "init", "--yes", "--label", "Development")).Exit);
        Assert.Equal(0, (await Run(host, "pull", "--yes", "--json")).Exit);
        Assert.Equal(0, (await Run(host, "config", "set", "project.values", "local-settings")).Exit);
        Assert.Equal(0, (await Run(host, "config", "set", "project.secrets", "local-settings")).Exit);
        Assert.Equal(LocalTargetKind.LocalSettings, host.Binding!.ValuesTarget.Kind);

        // Bind the remotes.
        Assert.Equal(0, (await Run(host, "config", "set", "project.remote.app1.dev", app1)).Exit);
        Assert.Equal(0, (await Run(host, "config", "set", "project.remote.app2.dev", app2)).Exit);
        var (exit, output) = await Run(host, "config", "list", "--json");
        Assert.Equal(0, exit);
        Assert.Contains("project.remote.app1.dev", output);
        Assert.Contains("project.remote.app2.dev", output);

        // Health: one MigrationCandidate per app (keys and names only).
        (exit, output) = await Run(host, "status", "--check", "--json");
        Assert.Equal(0, exit);
        var candidates = ScenarioJson.Parse(output).GetProperty("findings").EnumerateArray()
            .Where(f => f.GetProperty("kind").GetString() == "migrationCandidate").ToList();
        Assert.Equal(2, candidates.Count);

        // Classification.
        (exit, output) = await Run(host, "diff", "dev@app1", "dev", "--json");
        Assert.Equal(0, exit);
        var proposal = ScenarioJson.Parse(output);
        Assert.Equal("moveToService", Class(proposal, "Shared:Mode"));
        Assert.Equal("globalCandidate", Class(proposal, "Common:Region"));
        // ADR 0014 rule 3: platform keys are never read into migration, so they are not even listed (rule 6's Keep is the planner's second line).
        Assert.DoesNotContain("WEBSITE_RUN_FROM_PACKAGE", output);
        Assert.DoesNotContain("AzureWebJobsStorage", output);
        Assert.Equal("moveToService", Class(proposal, "Db:Password"));
        Assert.Contains("secrets/db", output);

        // Step 1: copy Shared:* into App Configuration.
        (exit, output) = await Run(host, "promote", "dev@app1", "dev", "--key", "Shared:*", "--yes");
        Assert.Equal(0, exit);
        Assert.Equal("blue", host.AppConfig.Get(Store, "orders:Shared:Mode", "Development")?.Text);
        Assert.Null(host.AppConfig.Get(Store, "orders:Common:Region", "Development"));
        Assert.Equal(existingSeeded, host.AppConfig.Get(Store, "orders:Existing", "Development"));

        (exit, output) = await Run(host, "diff", "dev@app1", "dev", "--json");
        Assert.Equal(0, exit);
        proposal = ScenarioJson.Parse(output);
        Assert.Equal("alreadyThere", Class(proposal, "Shared:Mode"));
        Assert.Equal("moveToService", Class(proposal, "Db:Password"));

        // Step 1 for a Key Vault reference: copied as the same reference, no secret value read or written.
        (exit, output) = await Run(host, "promote", "dev@app1", "dev", "--key", "Db:Password", "--yes");
        Assert.Equal(0, exit);
        Assert.Equal(new ConfigValue.KeyVaultRef(new Uri("https://kv.vault.azure.net/secrets/db")), host.AppConfig.Get(Store, "orders:Db:Password", "Development")?.Value);
        (exit, output) = await Run(host, "diff", "dev@app1", "dev", "--json");
        Assert.Equal("alreadyThere", Class(ScenarioJson.Parse(output), "Db:Password"));

        // Step 2: remove the migrated key from app1.
        (exit, output) = await Run(host, "promote", "dev@app1", "dev", "--delete", "--yes");
        Assert.Equal(0, exit);
        Assert.Contains("restarts the app", output);
        Assert.Contains("Shared:Mode", output);
        Assert.Contains("Db:Password", output);
        var after = (await host.RemoteSettings.ReadAsync(app1, null, default)).Settings;
        Assert.DoesNotContain("Shared__Mode", after.Keys);
        Assert.DoesNotContain("Shared:Mode", after.Keys);
        Assert.Equal("1", after["WEBSITE_RUN_FROM_PACKAGE"]);
        Assert.Equal("UseDevelopmentStorage=true", after["AzureWebJobsStorage"]);
        Assert.DoesNotContain("Db__Password", after.Keys);
        Assert.Equal("westeurope", after["Common:Region"]);
        var untouched = (await host.RemoteSettings.ReadAsync(app2, null, default)).Settings;
        Assert.Equal("green", untouched["Shared__Mode"]);

        // Pull from the remote: no platform keys in the local file.
        (exit, output) = await Run(host, "pull", "--remote", "app1", "--yes", "--json");
        Assert.Equal(0, exit);
        var local = await File.ReadAllTextAsync(localSettings);
        Assert.Contains("Common:Region", local);
        Assert.DoesNotContain("WEBSITE_RUN_FROM_PACKAGE", local);
        Assert.DoesNotContain("AzureWebJobsStorage", local);

        Assert.All(_outputs, o => Assert.DoesNotContain(Canary, o));
        Assert.DoesNotContain(Canary, host.State.SnapshotJson(host.Repo, "dev") ?? "");
    }

    [Fact]
    public async Task Without_remote_pull_reads_App_Configuration_only()
    {
        var (host, app1, _, localSettings) = Arrange();
        Assert.Equal(0, (await Run(host, "init", "--yes", "--label", "Development")).Exit);
        Assert.Equal(0, (await Run(host, "pull", "--yes", "--json")).Exit);
        Assert.Equal(0, (await Run(host, "config", "set", "project.values", "local-settings")).Exit);
        Assert.Equal(0, (await Run(host, "config", "set", "project.secrets", "local-settings")).Exit);
        Assert.Equal(0, (await Run(host, "config", "set", "project.remote.app1.dev", app1)).Exit);

        var (exit, output) = await Run(host, "pull", "--force", "--json");
        Assert.True(exit == 0, output);

        Assert.Equal(0, exit);
        var local = await File.ReadAllTextAsync(localSettings);
        Assert.Contains("Existing", local);
        Assert.DoesNotContain("Shared", local);
        Assert.DoesNotContain("Common", local);
        Assert.All(_outputs, o => Assert.DoesNotContain(Canary, o));
    }
}
