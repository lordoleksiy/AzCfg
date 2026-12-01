using AzCfg.Core.Model;

namespace AzCfg.Ui.Application.Configuration;

/// <summary>
/// Names of the local sources used by <c>ProjectSession.SourceFilter</c> and the Source column:
/// <c>user-secrets</c>, <c>appsettings.local.json</c>, <c>local.settings.json</c> (compared OrdinalIgnoreCase).
/// </summary>
public static class LocalSources
{
    public const string UserSecrets = "user-secrets";
    public const string AppSettingsLocal = "appsettings.local.json";
    public const string LocalSettings = "local.settings.json";

    public static string Of(LocalTargetKind kind) => kind switch
    {
        LocalTargetKind.UserSecrets => UserSecrets,
        LocalTargetKind.AppSettingsLocal => AppSettingsLocal,
        LocalTargetKind.LocalSettings => LocalSettings,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary><c>true</c> when <paramref name="filter"/> is null, or <paramref name="cell"/> was read from that source.</summary>
    public static bool Matches(LocalCell? cell, string? filter) =>
        filter is null || (cell is not null && string.Equals(Of(cell.Source.Kind), filter, StringComparison.OrdinalIgnoreCase));
}
