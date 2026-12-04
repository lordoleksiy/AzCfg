using AzCfg.Core.Model;
using AzCfg.Infrastructure.Local;

namespace AzCfg.Cli.Tests.Scenario;

/// <summary>
/// ADR 0019 D1: the real <see cref="LocalSettingsTarget"/> on a temp directory behind the real command tree. After the first pull the
/// developer hand-edits <c>local.settings.json</c> (a comment, an unrelated <c>Host</c> section); later pulls patch only the
/// changed keys, so the edits survive byte for byte, and push never touches the file.
/// </summary>
public sealed class LocalSettingsPatchScenarioTests : IDisposable
{
    private const string Store = "https://orders-dev.azconfig.io";
    private const string Vault = "https://kv-orders-dev.vault.azure.net";
    private const string Canary = "CANARY-local-settings-patch";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "azcfg-scenario-patch", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task Pull_after_a_hand_edit_keeps_comments_and_other_sections_and_push_leaves_the_file_alone()
    {
        var host = new ScenarioHost(null, _root);
        host.Detector = new(new ProjectInfo(host.Repo, host.CsprojPath, "Orders", true, null));
        host.ExtraTargets.Add(new LocalSettingsTarget());
        Directory.CreateDirectory(Path.GetDirectoryName(host.CsprojPath)!);
        using (var git = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("git", ["init", "-q", _root]) { RedirectStandardOutput = true, RedirectStandardError = true })!)
        {
            git.WaitForExit();
        }

        await File.WriteAllTextAsync(Path.Combine(_root, ".gitignore"), "local.settings.json\n");
        var file = Path.Combine(Path.GetDirectoryName(host.CsprojPath)!, "local.settings.json");
        host.Discovery.AddStore("appcs-orders-dev", Store);
        host.AppConfig.Set(Store, "orders:Api:Url", "https://api", "Development");
        host.AppConfig.Set(Store, "orders:Api:Timeout", "30", "Development");
        host.AppConfig.SetSecretReference(Store, "orders:Db:Password", host.Secrets.Add(Vault, "orders--Db--Password", Canary), "Development");
        List<string> outputs = [];

        Assert.Equal(0, (await host.RunAsync("init", "--yes", "--label", "Development")).Exit);
        Assert.Equal(0, (await host.RunAsync("pull", "--yes", "--json")).Exit);
        Assert.Equal(0, (await host.RunAsync("config", "set", "project.values", "local-settings")).Exit);
        Assert.Equal(0, (await host.RunAsync("config", "set", "project.secrets", "local-settings")).Exit);

        // The first pull creates the file (flat keys under Values).
        var (exit, output) = await host.RunAsync("pull", "--force", "--json");
        Assert.Equal(0, exit);
        outputs.Add(output);
        var created = await File.ReadAllTextAsync(file);
        Assert.Contains("\"Api:Url\": \"https://api\"", created, StringComparison.Ordinal);
        Assert.Contains(Canary, created, StringComparison.Ordinal);

        // Hand edit: a comment and an unrelated section.
        var newLine = created.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var edited = created.Insert(created.IndexOf('{', StringComparison.Ordinal) + 1, $" // keep me{newLine}  \"Host\": {{ \"CORS\": \"*\" }},");
        await File.WriteAllTextAsync(file, edited);

        // A remote change is patched in; everything else is byte-identical.
        host.AppConfig.Set(Store, "orders:Api:Timeout", "60", "Development");
        (exit, output) = await host.RunAsync("pull", "--json");
        Assert.Equal(0, exit);
        outputs.Add(output);
        var pulled = await File.ReadAllTextAsync(file);
        Assert.Equal(edited.Replace("\"30\"", "\"60\"", StringComparison.Ordinal), pulled);

        // A local edit of a managed value is pushed; push never rewrites the file.
        var changed = pulled.Replace("\"https://api\"", "\"https://api-v2\"", StringComparison.Ordinal);
        await File.WriteAllTextAsync(file, changed);
        (exit, output) = await host.RunAsync("push", "--yes", "--json");
        Assert.Equal(0, exit);
        outputs.Add(output);
        ScenarioJson.AssertApplied(output, 1);
        Assert.Equal("https://api-v2", host.AppConfig.Get(Store, "orders:Api:Url", "Development")!.Text);
        Assert.Equal(changed, await File.ReadAllTextAsync(file));

        // A pull after a remote change keeps the hand edit and the pushed value.
        host.AppConfig.Set(Store, "orders:Api:Timeout", "90", "Development");
        (exit, output) = await host.RunAsync("pull", "--json");
        Assert.Equal(0, exit);
        outputs.Add(output);
        Assert.Equal(changed.Replace("\"60\"", "\"90\"", StringComparison.Ordinal), await File.ReadAllTextAsync(file));

        Assert.All(outputs, o => Assert.DoesNotContain(Canary, o, StringComparison.Ordinal));
        Assert.DoesNotContain(Canary, host.State.SnapshotJson(host.Repo, "dev"), StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(file)!, "*.tmp"));
    }
}
