using System.Text.Json.Serialization;

namespace AzCfg.Core.Model;

/// <summary>
/// A local file a developer has bound a project's values or secrets to, together with its serialization
/// format (decision 1). <see cref="ProjectPath"/> is the path to the project's <c>.csproj</c> file.
/// <see cref="LocalTargetKind.LocalSettings"/> requires <see cref="LocalFileFormat.FlatDictionary"/> —
/// nested JSON is forbidden for it, since Azure Functions Core Tools reads only a flat string dictionary
/// from <c>Values</c>. <see cref="FileName"/> (ADR 0017 D1) is a bare file name next to the <c>.csproj</c>:
/// for <see cref="LocalTargetKind.AppSettings"/> <c>appsettings.json</c> or <c>appsettings.{Name}.json</c> (not
/// <c>appsettings.local.json</c>), for <see cref="LocalTargetKind.AppSettingsLocal"/> any <c>*.json</c> name other than
/// <c>appsettings.json</c>; <c>null</c> for the other kinds. <c>null</c> means the kind's default (<see cref="ResolvedFileName"/>).
/// </summary>
public sealed record LocalTargetBinding(LocalTargetKind Kind, string ProjectPath, LocalFileFormat Format, string? FileName = null)
{
    private const string Json = ".json";
    private const string AppSettingsJson = "appsettings.json";
    private const string AppSettingsLocalJson = "appsettings.local.json";

    // Get-only properties: a `with` expression cannot bypass the validation below.
    public LocalTargetKind Kind { get; } = Kind;

    public string ProjectPath { get; } = Validate(ProjectPath, Kind, Format);

    public LocalFileFormat Format { get; } = Format;

    public string? FileName { get; } = ValidateFileName(FileName, Kind);

    /// <summary><see cref="FileName"/>, or the kind's default file name when it is <c>null</c>. Not serialized.</summary>
    [JsonIgnore]
    public string ResolvedFileName => FileName ?? Kind switch
    {
        LocalTargetKind.AppSettings => AppSettingsJson,
        LocalTargetKind.AppSettingsLocal => AppSettingsLocalJson,
        LocalTargetKind.LocalSettings => "local.settings.json",
        LocalTargetKind.UserSecrets => "secrets.json",
        _ => throw new InvalidOperationException($"Unknown target kind {Kind}."),
    };

    private static string Validate(string projectPath, LocalTargetKind kind, LocalFileFormat format)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);

        if (kind == LocalTargetKind.LocalSettings && format != LocalFileFormat.FlatDictionary)
        {
            throw new ArgumentException(
                $"{LocalTargetKind.LocalSettings} requires {LocalFileFormat.FlatDictionary} format.", nameof(format));
        }

        if (kind == LocalTargetKind.AppSettings && format != LocalFileFormat.NestedJson)
        {
            throw new ArgumentException(
                $"{LocalTargetKind.AppSettings} requires {LocalFileFormat.NestedJson} format.", nameof(format));
        }

        return projectPath;
    }

    private static string? ValidateFileName(string? fileName, LocalTargetKind kind)
    {
        if (fileName is null)
        {
            return null;
        }

        var valid = kind switch
        {
            LocalTargetKind.AppSettings => IsBareJsonName(fileName) && IsAppSettingsName(fileName)
                && !fileName.Equals(AppSettingsLocalJson, StringComparison.OrdinalIgnoreCase),
            LocalTargetKind.AppSettingsLocal => IsBareJsonName(fileName)
                && !fileName.Equals(AppSettingsJson, StringComparison.OrdinalIgnoreCase),
            _ => false,
        };

        return valid
            ? fileName
            : throw new ArgumentException($"File name '{fileName}' is not valid for a {kind} target.", nameof(FileName));
    }

    private static bool IsBareJsonName(string fileName) =>
        fileName.Length > Json.Length
        && fileName.EndsWith(Json, StringComparison.OrdinalIgnoreCase)
        && fileName.IndexOfAny(['/', '\\', ':']) < 0
        && fileName.Trim() == fileName;

    /// <summary><c>appsettings.json</c> or <c>appsettings.{Name}.json</c> with a non-empty name.</summary>
    private static bool IsAppSettingsName(string fileName)
    {
        if (fileName.Equals(AppSettingsJson, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        const string prefix = "appsettings.";
        return fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && fileName.Length > prefix.Length + Json.Length
            && !fileName[prefix.Length..^Json.Length].Contains('.', StringComparison.Ordinal);
    }
}
