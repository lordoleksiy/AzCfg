using AzCfg.Core.Model;

namespace AzCfg.Core.Migration;

/// <summary>
/// Input of <c>MigrationPlanner</c> (pure): the apps bound in the workspace for one environment and the App Configuration
/// entries keyed by service: each list holds that service's entries plus the <c>global:</c> entries (<see cref="ConfigScope.Global"/>).
/// </summary>
public sealed record MigrationInput(
    string Environment,
    IReadOnlyList<MigrationApp> Apps,
    IReadOnlyDictionary<string, IReadOnlyList<ConfigEntry>> AppConfigurationByService,
    IReadOnlyList<string> PlatformIgnore);
