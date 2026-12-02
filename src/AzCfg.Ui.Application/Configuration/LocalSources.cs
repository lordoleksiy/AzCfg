using AzCfg.Core.Model;

namespace AzCfg.Ui.Application.Configuration;

/// <summary>
/// Names of the local sources used by <c>ProjectSession.SourceFilter</c> and the Source column: <c>user-secrets</c>, else the
/// target's file name (<c>appsettings.local.json</c>, <c>local.settings.json</c>, <c>appsettings.json</c>, a custom
/// <see cref="LocalTargetBinding.FileName"/>; ADR 0017 D1), compared OrdinalIgnoreCase.
/// </summary>
public static class LocalSources
{
    public const string UserSecrets = "user-secrets";
    public const string AppSettingsLocal = "appsettings.local.json";
    public const string LocalSettings = "local.settings.json";
    public const string AppSettings = "appsettings.json";

    /// <summary>The default source name of a target kind (its default file name).</summary>
    public static string Of(LocalTargetKind kind) => kind switch
    {
        LocalTargetKind.UserSecrets => UserSecrets,
        LocalTargetKind.AppSettingsLocal => AppSettingsLocal,
        LocalTargetKind.LocalSettings => LocalSettings,
        LocalTargetKind.AppSettings => AppSettings,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>The source name of a bound target: <c>user-secrets</c>, else <see cref="LocalTargetBinding.ResolvedFileName"/>.</summary>
    public static string Of(LocalTargetBinding target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Kind == LocalTargetKind.UserSecrets ? UserSecrets : target.ResolvedFileName;
    }

    /// <summary><c>true</c> when <paramref name="filter"/> is null, or <paramref name="cell"/> was read from that source.</summary>
    public static bool Matches(LocalCell? cell, string? filter) =>
        filter is null || (cell is not null && string.Equals(Of(cell.Source), filter, StringComparison.OrdinalIgnoreCase));
}
