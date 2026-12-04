namespace AzCfg.Core.Model;

/// <summary>
/// Builds the <see cref="ProjectFileSet"/> of a binding (ADR 0020 D2), pure: the bound targets first (values, then secrets), then the
/// other existing <c>appsettings*.json</c> of the project folder, included by default and as <see cref="ProjectBinding.FileSet"/> says.
/// <c>local.settings.json</c> and user-secrets take part only when bound; a file that does not exist is not listed unless it is bound.
/// </summary>
public static class ProjectFileSetBuilder
{
    /// <summary>
    /// <paramref name="scanned"/> are the config files of the project (<c>IWorkspaceScanner</c>). A bound file exists when the scan
    /// lists it as existing, or when <paramref name="existingBound"/> (a check by the target itself) says so, if given.
    /// </summary>
    public static ProjectFileSet Build(ProjectBinding binding, IReadOnlyList<ConfigFileInfo> scanned, IReadOnlySet<LocalTargetBinding>? existingBound = null)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(scanned);

        LocalTargetBinding[] bound = [.. new[] { binding.ValuesTarget, binding.SecretsTarget }.Distinct()];
        List<ProjectFileEntry> files = [.. bound.Select(b => new ProjectFileEntry(
            b,
            b == binding.ValuesTarget ? ProjectFileRole.ValuesTarget : ProjectFileRole.SecretsTarget,
            existingBound?.Contains(b) ?? ExistsInScan(b, scanned)))];

        var choices = (binding.FileSet ?? [])
            .GroupBy(c => c.FileName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Last().Included, StringComparer.OrdinalIgnoreCase);
        var project = binding.ValuesTarget.ProjectPath;
        foreach (var info in scanned.Where(i => i.Exists).OrderBy(i => i.Kind == ConfigFileKind.AppSettings ? 0 : 1).ThenBy(i => Path.GetFileName(i.Path), StringComparer.Ordinal))
        {
            if (Candidate(info, project) is not { } target || bound.Any(b => SameFile(b, target)) || files.Exists(f => SameFile(f.Target, target)))
            {
                continue;
            }

            var included = choices.GetValueOrDefault(target.ResolvedFileName, true);
            files.Add(new(target, included ? ProjectFileRole.Included : ProjectFileRole.Excluded, true));
        }

        return new(files, binding.FileSet is not { Count: > 0 });
    }

    /// <summary>The default target of a scanned <c>appsettings*.json</c>; <c>null</c> for every other kind of file.</summary>
    private static LocalTargetBinding? Candidate(ConfigFileInfo info, string project) => info.Kind switch
    {
        ConfigFileKind.AppSettings => new(LocalTargetKind.AppSettings, project, LocalFileFormat.NestedJson),
        ConfigFileKind.AppSettingsEnvironment => new(LocalTargetKind.AppSettings, project, LocalFileFormat.NestedJson, Path.GetFileName(info.Path)),
        ConfigFileKind.AppSettingsLocal => new(LocalTargetKind.AppSettingsLocal, project, LocalFileFormat.NestedJson),
        _ => null,
    };

    private static bool ExistsInScan(LocalTargetBinding target, IReadOnlyList<ConfigFileInfo> scanned) =>
        target.Kind == LocalTargetKind.UserSecrets
            ? scanned.Any(i => i.Kind == ConfigFileKind.UserSecrets && i.Exists)
            : scanned.Any(i => i.Exists && Named(i.Path, target.ResolvedFileName));

    private static bool Named(string path, string fileName) =>
        string.Equals(Path.GetFileName(path), fileName, StringComparison.OrdinalIgnoreCase);

    private static bool SameFile(LocalTargetBinding a, LocalTargetBinding b) =>
        a.Kind == LocalTargetKind.UserSecrets
            ? b.Kind == LocalTargetKind.UserSecrets
            : b.Kind != LocalTargetKind.UserSecrets && string.Equals(a.ResolvedFileName, b.ResolvedFileName, StringComparison.OrdinalIgnoreCase);
}
