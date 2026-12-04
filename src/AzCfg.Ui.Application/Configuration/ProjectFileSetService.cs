using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;

namespace AzCfg.Ui.Application.Configuration;

/// <summary>
/// <see cref="IProjectFileSetService"/> (ADR 0020 D2): the config files of the project folder (<see cref="IWorkspaceScanner"/>, scanned
/// from the project folder only) and the bound targets (<see cref="ILocalTarget.InspectAsync"/>) become a
/// <see cref="ProjectFileSet"/> through <see cref="ProjectFileSetBuilder"/>; overrides are saved in <see cref="ProjectBinding.FileSet"/>.
/// </summary>
internal sealed class ProjectFileSetService(IWorkspaceScanner scanner, LocalTargetAccess access, IUserStateStore state) : IProjectFileSetService
{
    public async Task<ProjectFileSet> GetAsync(ProjectBinding binding, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(binding);

        var existing = new HashSet<LocalTargetBinding>();
        foreach (var target in new[] { binding.ValuesTarget, binding.SecretsTarget }.Distinct())
        {
            if ((await access.For(target).InspectAsync(target, ct)).Exists)
            {
                existing.Add(target);
            }
        }

        return ProjectFileSetBuilder.Build(binding, await ScanAsync(binding.ValuesTarget.ProjectPath, ct), existing);
    }

    public async Task<ProjectBinding> SetIncludedAsync(ProjectBinding binding, string fileName, bool included, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

        var set = await GetAsync(binding, ct);
        var entry = set.Files.FirstOrDefault(f => string.Equals(f.Target.ResolvedFileName, fileName, StringComparison.OrdinalIgnoreCase) && f.Target.Kind != LocalTargetKind.UserSecrets)
            ?? throw new InvalidOperationException($"{fileName} is not a file of the project.");
        if (entry.Role is ProjectFileRole.ValuesTarget or ProjectFileRole.SecretsTarget)
        {
            throw new InvalidOperationException($"{fileName} is a bound target of the project and cannot be excluded.");
        }

        // Included is the default of every non-bound file, so only an exclusion is stored.
        var name = entry.Target.ResolvedFileName;
        List<ProjectFileChoice> choices = [.. (binding.FileSet ?? []).Where(c => !string.Equals(c.FileName, name, StringComparison.OrdinalIgnoreCase))];
        if (!included)
        {
            choices.Add(new(name, false));
        }

        return await SaveAsync(binding with { FileSet = choices.Count == 0 ? null : choices }, ct);
    }

    public Task<ProjectBinding> ResetAsync(ProjectBinding binding, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(binding);
        return SaveAsync(binding with { FileSet = null }, ct);
    }

    private async Task<ProjectBinding> SaveAsync(ProjectBinding updated, CancellationToken ct)
    {
        await state.SaveBindingAsync(updated, ct);
        return updated;
    }

    private async Task<IReadOnlyList<ConfigFileInfo>> ScanAsync(string csprojPath, CancellationToken ct)
    {
        // Only a project that exists is scanned (from its own folder): a binding to a missing project never walks an unrelated tree.
        var folder = Path.GetDirectoryName(csprojPath);
        if (string.IsNullOrEmpty(folder) || !File.Exists(csprojPath))
        {
            return [];
        }

        var scan = await scanner.ScanAsync(folder, ct);
        var project = scan.Projects.FirstOrDefault(p => string.Equals(Path.GetFullPath(p.Project.CsprojPath), Path.GetFullPath(csprojPath), StringComparison.OrdinalIgnoreCase));
        return project?.ConfigFiles ?? [];
    }
}
