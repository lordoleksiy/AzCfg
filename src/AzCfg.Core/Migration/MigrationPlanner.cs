using AzCfg.Core.Model;
using AzCfg.Core.Sync;

namespace AzCfg.Core.Migration;

/// <summary>
/// Pure classification of App Settings against App Configuration (ADR 0014, amendment 2, rule 6). Nothing is decided from
/// names, <c>launchSettings.json</c> or code: platform keys and <see cref="MigrationApp.Keep"/> → Keep; the key in App Configuration
/// (the app's service scope, else global) → AlreadyThere / Drift; otherwise GlobalCandidate when key and value (secrets: the
/// same Key Vault reference) match in at least two apps, else MoveToService.
/// </summary>
public static class MigrationPlanner
{
    /// <summary>Fixed advice always present in <see cref="MigrationProposal.Hints"/>.</summary>
    public const string KeepHint = "Functions trigger connections and the App Configuration endpoint must stay in App Settings — mark them Keep";

    public static MigrationProposal Plan(MigrationInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var apps = input.Apps.Select(a => (App: a, Entries: a.Settings.Where(s => s.Scope == ConfigScope.Service).ToList())).ToList();
        List<MigrationItem> items = [];
        foreach (var (app, entries) in apps)
        {
            foreach (var entry in entries)
            {
                items.Add(Classify(input, app, entry, apps));
            }
        }

        return new(
            input.Environment,
            [.. items.OrderBy(i => i.Remote, StringComparer.Ordinal).ThenBy(i => i.Key, StringComparer.Ordinal)],
            [KeepHint]);
    }

    private static MigrationItem Classify(MigrationInput input, MigrationApp app, ConfigEntry entry, List<(MigrationApp App, List<ConfigEntry> Entries)> apps)
    {
        MigrationItem Item(MigrationClassification kind, string? reason = null, ConfigValue? remoteValue = null) =>
            new(app.Remote, app.Service, entry.Key, entry.Value, kind, reason, remoteValue);

        if (input.PlatformIgnore.FirstOrDefault(p => IgnoreRules.IsIgnored([p], entry.Key, ConfigScope.Service)) is { } platform)
        {
            return Item(MigrationClassification.Keep, $"platform key ({platform})");
        }

        if (app.Keep?.FirstOrDefault(p => IgnoreRules.IsIgnored([p], entry.Key, ConfigScope.Service)) is { } keep)
        {
            return Item(MigrationClassification.Keep, $"Keep pattern {keep}");
        }

        var configured = input.AppConfigurationByService.TryGetValue(app.Service, out var existing) ? existing : [];
        var current = configured.FirstOrDefault(e => e.Key == entry.Key && e.Scope == ConfigScope.Service)
            ?? configured.FirstOrDefault(e => e.Key == entry.Key && e.Scope == ConfigScope.Global);
        if (current is not null)
        {
            return SameValue(current.Value, entry.Value)
                ? Item(MigrationClassification.AlreadyThere, current.Scope == ConfigScope.Global ? "same value in global" : "same value in App Configuration", current.Value)
                : Item(MigrationClassification.Drift, "different value in App Configuration", current.Value);
        }

        var others = apps
            .Where(a => a.App != app && !IsKept(input, a.App, entry.Key) && a.Entries.Any(e => e.Key == entry.Key && SameValue(e.Value, entry.Value)))
            .Select(a => a.App.Remote)
            .ToList();
        return others.Count > 0
            ? Item(MigrationClassification.GlobalCandidate, $"same value in {string.Join(", ", others.Prepend(app.Remote).Order(StringComparer.Ordinal))}")
            : Item(MigrationClassification.MoveToService);
    }

    private static bool IsKept(MigrationInput input, MigrationApp app, string key) =>
        IgnoreRules.IsIgnored(input.PlatformIgnore, key, ConfigScope.Service) || IgnoreRules.IsIgnored(app.Keep, key, ConfigScope.Service);

    private static bool SameValue(ConfigValue a, ConfigValue b) => (a, b) switch
    {
        (ConfigValue.Plain x, ConfigValue.Plain y) => string.Equals(x.Value, y.Value, StringComparison.Ordinal),
        _ => RefUri(a) is { } ua && RefUri(b) is { } ub && ua == ub,
    };

    private static Uri? RefUri(ConfigValue value) => value switch
    {
        ConfigValue.KeyVaultRef r => r.SecretUri,
        ConfigValue.ResolvedSecret r => r.SecretUri,
        _ => null,
    };
}
