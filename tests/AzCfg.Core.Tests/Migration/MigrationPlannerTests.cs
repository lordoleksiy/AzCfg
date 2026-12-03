using AzCfg.Core.Migration;
using AzCfg.Core.Model;

namespace AzCfg.Core.Tests.Migration;

public sealed class MigrationPlannerTests
{
    private static readonly string[] Platform = ["WEBSITE_*", "FUNCTIONS_*"];

    private static ConfigEntry Plain(string key, string value, ConfigScope scope = ConfigScope.Service) => new(key, scope, new ConfigValue.Plain(value));
    private static ConfigEntry Ref(string key, string uri, ConfigScope scope = ConfigScope.Service) => new(key, scope, new ConfigValue.KeyVaultRef(new(uri)));

    private static MigrationApp App(string name, IReadOnlyList<string>? keep, params ConfigEntry[] settings) => new(name, name, settings, keep);

    private static MigrationProposal Plan(IReadOnlyList<MigrationApp> apps, Dictionary<string, IReadOnlyList<ConfigEntry>>? ac = null) =>
        MigrationPlanner.Plan(new("dev", apps, ac ?? [], Platform));

    private static MigrationClassification Of(MigrationProposal p, string remote, string key) =>
        p.Items.Single(i => i.Remote == remote && i.Key == key).Classification;

    [Fact]
    public void SharedNameWithDifferentValues_IsMoveToServiceForEach()
    {
        var p = Plan([App("api", null, Plain("Mode", "a")), App("worker", null, Plain("Mode", "b"))]);

        Assert.Equal(MigrationClassification.MoveToService, Of(p, "api", "Mode"));
        Assert.Equal(MigrationClassification.MoveToService, Of(p, "worker", "Mode"));
    }

    [Fact]
    public void IdenticalInTwoApps_IsGlobalCandidate_UniqueIsMoveToService()
    {
        var p = Plan([App("api", null, Plain("Mode", "a"), Plain("Only", "x")), App("worker", null, Plain("Mode", "a"))]);

        Assert.Equal(MigrationClassification.GlobalCandidate, Of(p, "api", "Mode"));
        Assert.Equal(MigrationClassification.GlobalCandidate, Of(p, "worker", "Mode"));
        Assert.Equal(MigrationClassification.MoveToService, Of(p, "api", "Only"));
        Assert.Contains("worker", p.Items.Single(i => i.Remote == "api" && i.Key == "Mode").Reason);
    }

    [Fact]
    public void PlatformAndKeepPatterns_AreKeep_AndDoNotCountForGlobal()
    {
        var p = Plan([App("api", ["Trigger:*"], Plain("WEBSITE_X", "1"), Plain("Trigger:Conn", "c")), App("worker", null, Plain("Trigger:Conn", "c"))]);

        Assert.Equal(MigrationClassification.Keep, Of(p, "api", "WEBSITE_X"));
        Assert.Equal(MigrationClassification.Keep, Of(p, "api", "Trigger:Conn"));
        Assert.Equal(MigrationClassification.MoveToService, Of(p, "worker", "Trigger:Conn"));
    }

    [Fact]
    public void KeyVaultRefs_CompareByUri_AndStayRefs()
    {
        var uri = "https://v.vault.azure.net/secrets/pwd";
        var p = Plan([App("api", null, Ref("Pwd", uri)), App("worker", null, Ref("Pwd", uri)), App("batch", null, Ref("Pwd", "https://v.vault.azure.net/secrets/other"))]);

        Assert.Equal(MigrationClassification.GlobalCandidate, Of(p, "api", "Pwd"));
        Assert.Equal(MigrationClassification.MoveToService, Of(p, "batch", "Pwd"));
        Assert.IsType<ConfigValue.KeyVaultRef>(p.Items.First(i => i.Key == "Pwd").Value);
    }

    [Fact]
    public void AlreadyThere_SameValueInServiceScopeOrGlobal_ElseDrift()
    {
        var ac = new Dictionary<string, IReadOnlyList<ConfigEntry>>
        {
            ["api"] = [Plain("Same", "1"), Plain("Diff", "old"), Plain("G", "g", ConfigScope.Global), Ref("Pwd", "https://v.vault.azure.net/secrets/pwd")],
        };
        var p = Plan([App("api", null, Plain("Same", "1"), Plain("Diff", "new"), Plain("G", "g"), Ref("Pwd", "https://v.vault.azure.net/secrets/pwd"))], ac);

        Assert.Equal(MigrationClassification.AlreadyThere, Of(p, "api", "Same"));
        Assert.Equal(MigrationClassification.AlreadyThere, Of(p, "api", "G"));
        Assert.Equal(MigrationClassification.AlreadyThere, Of(p, "api", "Pwd"));
        var drift = p.Items.Single(i => i.Key == "Diff");
        Assert.Equal(MigrationClassification.Drift, drift.Classification);
        Assert.Equal(new ConfigValue.Plain("old"), drift.AppConfigurationValue);
    }

    [Fact]
    public void ServiceScopeWinsOverGlobalInAppConfiguration()
    {
        var ac = new Dictionary<string, IReadOnlyList<ConfigEntry>> { ["api"] = [Plain("K", "g", ConfigScope.Global), Plain("K", "s")] };

        var p = Plan([App("api", null, Plain("K", "s"))], ac);

        Assert.Equal(MigrationClassification.AlreadyThere, Of(p, "api", "K"));
    }

    [Fact]
    public void ItemsAreOrderedByRemoteThenKey_AndHintIsFixed()
    {
        var p = Plan([App("worker", null, Plain("B", "1"), Plain("A", "1")), App("api", null, Plain("Z", "1"), Plain("M", "2"))]);

        Assert.Equal(["api/M", "api/Z", "worker/A", "worker/B"], p.Items.Select(i => $"{i.Remote}/{i.Key}").ToArray());
        Assert.Equal("dev", p.Environment);
        Assert.Contains("Functions trigger connections and the App Configuration endpoint must stay in App Settings — mark them Keep", p.Hints);
    }
}
