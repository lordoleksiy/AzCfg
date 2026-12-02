using System.Text;
using AzCfg.Core.Model;
using AzCfg.Infrastructure.Local;

namespace AzCfg.Cli.Tests.Scenario;

/// <summary>
/// ADR 0017 Phase C: the <see cref="AppSettingsValuesScenarioTests"/> workflow against the real Infrastructure
/// <see cref="AppSettingsTarget"/> (in-place <c>JsonPatcher</c>) on a temp directory, with the real Core <c>SyncService</c> and
/// in-memory Azure. The seeded <c>appsettings.json</c> keeps its comments, order, trailing comma, <c>//@global</c> marker and
/// unmanaged keys byte for byte; only managed values change; the canary secret never reaches the file, <c>--json</c> or a snapshot.
/// </summary>
public sealed class AppSettingsRealFileScenarioTests : IDisposable
{
    private const string Store = "https://orders-dev.azconfig.io";
    private const string Canary = "CANARY-real-appsettings-s3cret";

    private const string Seed = """
        {
          // Framework defaults: never managed by azcfg.
          "Logging": {
            "LogLevel": {
              "Default": "Information", // local tuning
              "Microsoft.AspNetCore": "Warning"
            }
          },
          "AllowedHosts": "*",
          /* App Configuration values */
          "Api": {
            "Url": "https://old-api",
            "Timeout": "30"
          },
          "Shared": {
            "Region": "westeurope" //@global
          },
        }

        """;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "azcfg-scenario-real", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task Real_patcher_keeps_the_tracked_file_and_pushes_only_managed_keys()
    {
        var host = new ScenarioHost(null, _root) { AppSettingsTarget = new AppSettingsTarget() };
        var file = Path.Combine(Path.GetDirectoryName(host.CsprojPath)!, "appsettings.json");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, Seed);
        host.Discovery.AddStore("appcs-orders-dev", Store);
        host.AppConfig.Set(Store, "orders:Api:Url", "https://api", "Development");
        host.AppConfig.Set(Store, "orders:Api:Timeout", "30", "Development");
        host.AppConfig.Set(Store, "global:Shared:Region", "northeurope", "Development");
        host.AppConfig.SetSecretReference(Store, "orders:Db:Password", host.Secrets.Add("https://kv-orders-dev.vault.azure.net", "orders--Db--Password", Canary), "Development");
        List<string> outputs = [];

        Assert.Equal(0, (await host.RunAsync("init", "--yes", "--label", "Development")).Exit);
        var (exit, output) = await host.RunAsync("pull", "--yes", "--json");
        Assert.Equal(0, exit);
        outputs.Add(output);
        Assert.Equal(Seed, await File.ReadAllTextAsync(file));

        Assert.Equal(0, (await host.RunAsync("config", "set", "project.values", "appsettings:Orders", "--json")).Exit);
        Assert.Equal(new LocalTargetBinding(LocalTargetKind.AppSettings, host.CsprojPath, LocalFileFormat.NestedJson), host.Binding!.ValuesTarget);

        // Pull: only the managed values change; everything else byte-identical; the secret goes to user-secrets.
        (exit, output) = await host.RunAsync("pull", "--force", "--json");
        Assert.Equal(0, exit);
        outputs.Add(output);
        Assert.Contains(("trackedFileChanged", "appsettings.json"), ScenarioJson.Warnings(ScenarioJson.Parse(output)));
        var pulled = Seed
            .Replace("\"https://old-api\"", "\"https://api\"", StringComparison.Ordinal)
            .Replace("\"westeurope\"", "\"northeurope\"", StringComparison.Ordinal);
        Assert.Equal(pulled, await File.ReadAllTextAsync(file));
        Assert.Equal(Canary, host.Files.Local("Db:Password"));
        Assert.Null(host.Files.Local("Api:Url"));

        // Edit a managed and an unmanaged value in the file: only the managed one is planned; Logging is local only.
        var edited = pulled
            .Replace("\"https://api\"", "\"https://api-v2\"", StringComparison.Ordinal)
            .Replace("\"Information\"", "\"Debug\"", StringComparison.Ordinal);
        await File.WriteAllTextAsync(file, edited);
        (exit, output) = await host.RunAsync("plan", "--json");
        Assert.Equal(0, exit);
        outputs.Add(output);
        var plan = ScenarioJson.Parse(output);
        Assert.Equal([("update", "service", "Api:Url", "Development", "Development")], ScenarioJson.Changes(plan));
        Assert.Equal(["AllowedHosts", "Logging:LogLevel:Default", "Logging:LogLevel:Microsoft.AspNetCore"], ScenarioJson.Strings(plan, "localOnly"));

        (exit, output) = await host.RunAsync("push", "--yes", "--json");
        Assert.Equal(0, exit);
        outputs.Add(output);
        ScenarioJson.AssertApplied(output, 1);
        Assert.Equal("https://api-v2", host.AppConfig.Get(Store, "orders:Api:Url", "Development")!.Text);
        Assert.Empty(host.AppConfig.Copies(Store, "orders:Logging:LogLevel:Default"));
        Assert.Empty(host.AppConfig.Copies(Store, "orders:AllowedHosts"));
        Assert.Equal("northeurope", host.AppConfig.Get(Store, "global:Shared:Region", "Development")!.Text);
        Assert.Equal(edited, await File.ReadAllTextAsync(file));

        // Logging is pushed only when selected; push never touches the file.
        (exit, output) = await host.RunAsync("push", "--key", "Logging:*", "--yes", "--json");
        Assert.Equal(0, exit);
        outputs.Add(output);
        ScenarioJson.AssertApplied(output, 2);
        Assert.Equal("Debug", host.AppConfig.Get(Store, "orders:Logging:LogLevel:Default", "Development")!.Text);
        Assert.Empty(host.AppConfig.Copies(Store, "orders:AllowedHosts"));

        // A remote change pulls back into the same layout.
        host.AppConfig.Set(Store, "orders:Api:Timeout", "60", "Development");
        (exit, output) = await host.RunAsync("pull", "--json");
        Assert.Equal(0, exit);
        outputs.Add(output);
        Assert.Equal(edited.Replace("\"30\"", "\"60\"", StringComparison.Ordinal), await File.ReadAllTextAsync(file));

        var text = Encoding.UTF8.GetString(await File.ReadAllBytesAsync(file));
        Assert.DoesNotContain(Canary, text, StringComparison.Ordinal);
        Assert.DoesNotContain("Password", text, StringComparison.Ordinal);
        Assert.All(outputs, o => Assert.DoesNotContain(Canary, o, StringComparison.Ordinal));
        Assert.DoesNotContain(Canary, host.State.SnapshotJson(host.Repo, "dev"), StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(file)!, "*.tmp"));
    }
}
