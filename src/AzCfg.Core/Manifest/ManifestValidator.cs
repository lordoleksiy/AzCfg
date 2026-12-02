using AzCfg.Core.Model;
using AzCfg.Core.UseCases;

namespace AzCfg.Core.Manifest;

/// <summary>
/// Semantic rules of a <see cref="ProjectManifest"/> (ADR 0012, amendment 2). Schema-level rules that need the raw JSON
/// (unknown, missing, duplicate fields, wrong types) are checked by <see cref="ManifestSerializer"/>, which also runs
/// these. The git safety of the secrets target (ADR 0006) depends on the working tree and is enforced by the local
/// target at write time; here a target must be one of the known <c>config project.*</c> names.
/// </summary>
public static class ManifestValidator
{
    /// <summary>The newest <c>schemaVersion</c> this azcfg reads and writes.</summary>
    public const int SupportedSchemaVersion = 1;

    // KeyMapper's reserved global scope name (ADR 0004); a manifest is shared, so it is rejected regardless of the store.
    private const string GlobalServiceName = "global";
    private const string SecretsField = "secrets";

    /// <summary>The <c>target</c> names a manifest may use (as in <c>config project.values|secrets</c>).</summary>
    public static IReadOnlyList<string> KnownTargets { get; } = [.. ProjectLookup.KindNames.Select(k => k.Name)];

    /// <summary>Every problem found, in field order; empty when the manifest is valid. Messages never include values.</summary>
    public static IReadOnlyList<ManifestError> Validate(ProjectManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var errors = new List<ManifestError>();

        if (manifest.SchemaVersion > SupportedSchemaVersion)
        {
            errors.Add(UnsupportedVersion(manifest.SchemaVersion));
        }
        else if (manifest.SchemaVersion < 1)
        {
            errors.Add(Schema("schemaVersion", "'schemaVersion' must be a positive integer."));
        }

        if (string.IsNullOrWhiteSpace(manifest.Service))
        {
            errors.Add(Schema("service", "'service' must not be empty."));
        }
        else if (manifest.Service.Contains(':', StringComparison.Ordinal))
        {
            errors.Add(Schema("service", "'service' must not contain ':'."));
        }
        else if (manifest.Service.Equals(GlobalServiceName, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add(Schema("service", $"'service' must not be '{GlobalServiceName}' (reserved for the global scope)."));
        }

        ValidateTarget(errors, "values", manifest.Values);
        ValidateTarget(errors, "secrets", manifest.Secrets);

        var vaults = manifest.Vaults ?? new Dictionary<string, Uri>();

        // Environment names are case-insensitive (EnvironmentRules): "dev" and "Dev" are the same environment.
        foreach (var duplicate in vaults.Keys
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .GroupBy(k => k, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1))
        {
            errors.Add(Schema(
                $"vaults.{duplicate.Key}",
                $"'vaults' lists environment '{duplicate.Key}' more than once (names are case-insensitive)."));
        }

        foreach (var (environment, uri) in vaults)
        {
            if (string.IsNullOrWhiteSpace(environment))
            {
                errors.Add(Schema("vaults", "'vaults' must not contain an empty environment name."));
            }
            else if (uri is not { IsAbsoluteUri: true } || uri.Scheme != Uri.UriSchemeHttps)
            {
                errors.Add(Schema($"vaults.{environment}", $"'vaults.{environment}' must be an absolute https URI."));
            }
        }

        return errors;
    }

    internal static ManifestError UnsupportedVersion(decimal version) => new(
        ManifestErrorKind.UnsupportedVersion,
        "schemaVersion",
        $"'schemaVersion' {version} is newer than supported ({SupportedSchemaVersion}); update azcfg (dotnet tool update -g azcfg).");

    internal static ManifestError Schema(string field, string message) => new(ManifestErrorKind.Schema, field, message);

    private static void ValidateTarget(List<ManifestError> errors, string name, ManifestTarget? target)
    {
        if (target is null)
        {
            errors.Add(Schema(name, $"'{name}' is required."));
            return;
        }

        if (!KnownTargets.Contains(target.Target, StringComparer.Ordinal))
        {
            errors.Add(Schema($"{name}.target", $"'{name}.target' must be one of: {string.Join(", ", KnownTargets)}."));
        }
        else if (KindOf(target.Target) is var kind && name == SecretsField && kind == LocalTargetKind.AppSettings)
        {
            // ADR 0017 D1: a tracked appsettings file never holds secrets.
            errors.Add(Schema($"{name}.target", $"'{name}.target' cannot be '{target.Target}': it is a values-only target."));
        }
        else if (target.File is not null && !IsValidFile(kind, target.File))
        {
            errors.Add(Schema($"{name}.file", $"'{name}.file' is not a valid file name for target '{target.Target}'."));
        }

        if (!IsRelativeInside(target.Project))
        {
            errors.Add(Schema(
                $"{name}.project",
                $"'{name}.project' must be a relative path inside the manifest folder (no absolute path, no '..' above it)."));
        }
    }

    private static LocalTargetKind KindOf(string target) =>
        ProjectLookup.KindNames.First(k => k.Name.Equals(target, StringComparison.Ordinal)).Kind;

    /// <summary>The same file-name rule as <see cref="LocalTargetBinding.FileName"/> (ADR 0017 D1).</summary>
    private static bool IsValidFile(LocalTargetKind kind, string file)
    {
        try
        {
            var format = kind == LocalTargetKind.LocalSettings ? LocalFileFormat.FlatDictionary : LocalFileFormat.NestedJson;
            _ = new LocalTargetBinding(kind, "project.csproj", format, file);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static bool IsRelativeInside(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)
            || path[0] is '/' or '\\'
            || (path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':'))
        {
            return false;
        }

        var depth = 0;
        foreach (var segment in path.Split('/', '\\'))
        {
            if (segment == "..")
            {
                if (--depth < 0)
                {
                    return false;
                }
            }
            else if (segment is not ("" or "."))
            {
                depth++;
            }
        }

        return true;
    }
}
