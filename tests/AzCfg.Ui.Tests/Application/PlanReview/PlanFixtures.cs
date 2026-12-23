using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Plans;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Workspace;

namespace AzCfg.Ui.Tests.Application.PlanReview;

/// <summary>Builders of plan files, checks and a bound project for the Review plan tests.</summary>
internal static class PlanFixtures
{
    public const string Sentinel = "AZCFG-TEST-SECRET-7f3a";
    public const string ProjectId = "C:/src/Orders/Orders.csproj";

    public static readonly ConfigEnvironment Dev = new("dev", new Uri("https://appcs-dev.azconfig.io"), null, false);
    public static readonly ConfigEnvironment Stage = new("stage", new Uri("https://appcs-stage.azconfig.io"), null, false);
    public static readonly ConfigEnvironment Prod = new("prod", new Uri("https://appcs-prod.azconfig.io"), null, true);

    public static readonly DateTimeOffset Made = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    public static ProjectBinding Binding(string repo = "C:/src/Orders")
    {
        var target = new LocalTargetBinding(LocalTargetKind.UserSecrets, repo + "/Orders.csproj", LocalFileFormat.NestedJson);
        return new ProjectBinding(repo, "orders", target, target, new Dictionary<string, Uri> { ["stage"] = new("https://kv-stage.vault.azure.net") });
    }

    public static ProjectNode Node(ProjectBinding? binding) =>
        new(new WorkspaceProject(new ProjectInfo("C:/src/Orders", ProjectId, "Orders", false, null), []), binding);

    public static PlanFile File(params PlanFileRow[] rows) =>
        new(Made, "orders", new PlanFileSide("dev", Dev.StoreEndpoint), new PlanFileSide("stage", Stage.StoreEndpoint), rows);

    public static PlanFileRow SetRow(string key, string? value = "1", ConfigScope scope = ConfigScope.Service) =>
        new(key, scope, PlanOperation.Set, new PlanExpected(false)) { Value = value };

    public static PlanFileRow SecretRow(string key) =>
        new(key, ConfigScope.Service, PlanOperation.Set, new PlanExpected(false)) { Sensitive = true, SecretName = "orders--" + key.Replace(':', '-'), Vault = "kv-stage.vault.azure.net" };

    public static PlanCheckRow Row(string key, PlanStatus status, string? value = "1", bool exists = false) =>
        new(key, ConfigScope.Service, PlanOperation.Set, status)
        {
            Value = value,
            Current = exists ? new ComparisonValue(false, "old") : null,
            Now = new PlanExpected(exists, exists ? "etag" : null),
        };

    public static PlanCheckRow Blocked(string key, PlanReason reason, string message, bool exists = true) =>
        Row(key, PlanStatus.Blocked, exists: exists) with { Reason = reason, Message = message };

    public static PlanCheckRow SecretCheckRow(string key, PlanStatus status = PlanStatus.RequiresInput, bool canKeepPlain = false) =>
        new(key, ConfigScope.Service, PlanOperation.Set, status)
        {
            Sensitive = true,
            SecretName = "orders--" + key.Replace(':', '-'),
            Vault = "kv-stage.vault.azure.net",
            SecretAction = SecretAction.NewSecret,
            CanKeepPlain = canKeepPlain,
            Message = status == PlanStatus.RequiresInput ? "A value is needed." : null,
        };

    public static PlanCheck Check(ConfigEnvironment target, params PlanCheckRow[] rows) =>
        new("orders", "dev", target.Name, rows, new SyncPlan(Binding(), target, [.. rows.Where(r => r.Status == PlanStatus.Ready).Select(Change)], [], false, false));

    public static PlanCheck Check(params PlanCheckRow[] rows) => Check(Stage, rows);

    private static Change Change(PlanCheckRow row) =>
        row.Sensitive
            ? new Change(ChangeKind.CreateSecret, null, new ConfigEntry(row.Key, row.Scope, new ConfigValue.KeyVaultRef(new Uri($"https://{row.Vault}/secrets/{row.SecretName}"))), row.SecretName, new SecretString(Sentinel))
            : new Change(ChangeKind.Add, null, new ConfigEntry(row.Key, row.Scope, new ConfigValue.Plain(row.Value ?? string.Empty)));
}
