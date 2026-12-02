using AzCfg.Core.Model;

namespace AzCfg.Ui.Application.Workspace;

/// <summary>
/// How a config file row of the explorer relates to the project's binding (ADR 0017 D1, D6): whether it is the values and/or
/// secrets target, and which Browse filter its row opens. File names only; never reads a file.
/// </summary>
public static class ConfigFileTargets
{
    /// <summary>
    /// <c>true</c> when <paramref name="file"/> is the file of <paramref name="target"/>: same kind and, for a target with a file
    /// name that can vary (<c>appsettings.json</c> / <c>appsettings.{Name}.json</c>, a custom local file), the same name (ignore case).
    /// </summary>
    public static bool IsTarget(ConfigFileInfo file, LocalTargetBinding target)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(target);

        return (file.Kind, target.Kind) switch
        {
            (ConfigFileKind.UserSecrets, LocalTargetKind.UserSecrets) => true,
            (ConfigFileKind.LocalSettings, LocalTargetKind.LocalSettings) => true,
            (ConfigFileKind.AppSettingsLocal, LocalTargetKind.AppSettingsLocal) => target.FileName is null || SameName(file, target),
            (ConfigFileKind.AppSettings or ConfigFileKind.AppSettingsEnvironment, LocalTargetKind.AppSettings) => SameName(file, target),
            _ => false,
        };
    }

    /// <summary>"values" and/or "secrets" when the file is a bound target of <paramref name="binding"/>; empty otherwise.</summary>
    public static IReadOnlyList<string> Roles(ProjectBinding? binding, ConfigFileInfo file)
    {
        if (binding is null)
        {
            return [];
        }

        var roles = new List<string>(2);
        if (IsTarget(file, binding.ValuesTarget))
        {
            roles.Add("values");
        }

        if (IsTarget(file, binding.SecretsTarget))
        {
            roles.Add("secrets");
        }

        return roles;
    }

    /// <summary>The bound target the file is (values first); <c>null</c> when it is not a target.</summary>
    public static LocalTargetBinding? TargetOf(ProjectBinding? binding, ConfigFileInfo file) =>
        binding is null ? null
        : IsTarget(file, binding.ValuesTarget) ? binding.ValuesTarget
        : IsTarget(file, binding.SecretsTarget) ? binding.SecretsTarget
        : null;

    /// <summary>
    /// The Layers filter of an <c>appsettings.json</c> / <c>appsettings.{Env}.json</c> row: its file name and, for an environment
    /// file, the runtime environment that loads it (so the layer is read). <c>null</c> for any other file.
    /// </summary>
    public static (string FileName, string? RuntimeEnvironment)? LayerOf(ConfigFileInfo file)
    {
        ArgumentNullException.ThrowIfNull(file);
        var name = Path.GetFileName(file.Path);
        return file.Kind switch
        {
            ConfigFileKind.AppSettings => (name, null),
            ConfigFileKind.AppSettingsEnvironment => (name, file.EnvironmentName ?? EnvironmentOf(name)),
            _ => null,
        };
    }

    private static bool SameName(ConfigFileInfo file, LocalTargetBinding target) =>
        string.Equals(Path.GetFileName(file.Path), target.ResolvedFileName, StringComparison.OrdinalIgnoreCase);

    /// <summary><c>Staging</c> of <c>appsettings.Staging.json</c>; <c>null</c> for another name.</summary>
    private static string? EnvironmentOf(string fileName)
    {
        const string prefix = "appsettings.";
        const string suffix = ".json";
        return fileName.Length > prefix.Length + suffix.Length
            && fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
                ? fileName[prefix.Length..^suffix.Length]
                : null;
    }
}
