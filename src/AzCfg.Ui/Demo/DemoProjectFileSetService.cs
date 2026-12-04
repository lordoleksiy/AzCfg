using AzCfg.Core.Model;
using AzCfg.Ui.Application.Configuration;

namespace AzCfg.Ui.Demo;

/// <summary>
/// The demo's <see cref="IProjectFileSetService"/> (ADR 0020 D2): the bound targets plus the <c>appsettings*.json</c> files found next to the
/// project; the include flag lives in <see cref="ProjectBinding.FileSet"/>, returned to the caller as the real service does.
/// </summary>
public sealed class DemoProjectFileSetService : IProjectFileSetService
{
    public Task<ProjectFileSet> GetAsync(ProjectBinding binding, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(binding);
        var files = new List<ProjectFileEntry> { new(binding.ValuesTarget, ProjectFileRole.ValuesTarget, Exists(binding.ValuesTarget)) };
        if (binding.SecretsTarget != binding.ValuesTarget)
        {
            files.Add(new ProjectFileEntry(binding.SecretsTarget, ProjectFileRole.SecretsTarget, true));
        }

        var folder = Path.GetDirectoryName(binding.ValuesTarget.ProjectPath) ?? ".";
        var names = Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "appsettings*.json").Select(f => Path.GetFileName(f)).Order(StringComparer.OrdinalIgnoreCase).ToList()
            : [];
        foreach (var name in names.Where(n => !files.Any(f => f.Target.Kind != LocalTargetKind.UserSecrets && f.Target.ResolvedFileName.Equals(n, StringComparison.OrdinalIgnoreCase))))
        {
            var local = name.Equals("appsettings.local.json", StringComparison.OrdinalIgnoreCase);
            var target = new LocalTargetBinding(
                local ? LocalTargetKind.AppSettingsLocal : LocalTargetKind.AppSettings,
                binding.ValuesTarget.ProjectPath,
                LocalFileFormat.NestedJson,
                local || name.Equals("appsettings.json", StringComparison.OrdinalIgnoreCase) ? null : name);
            var included = binding.FileSet?.FirstOrDefault(c => c.FileName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Included ?? true;
            files.Add(new ProjectFileEntry(target, included ? ProjectFileRole.Included : ProjectFileRole.Excluded, true));
        }

        return Task.FromResult(new ProjectFileSet(files, binding.FileSet is null));
    }

    public Task<ProjectBinding> SetIncludedAsync(ProjectBinding binding, string fileName, bool included, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        if (binding.ValuesTarget.ResolvedFileName.Equals(fileName, StringComparison.OrdinalIgnoreCase)
            || binding.SecretsTarget.ResolvedFileName.Equals(fileName, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"{fileName} is a bound target and cannot be excluded.");
        }

        List<ProjectFileChoice> choices = [.. (binding.FileSet ?? []).Where(c => !c.FileName.Equals(fileName, StringComparison.OrdinalIgnoreCase)), new(fileName, included)];
        return Task.FromResult(binding with { FileSet = choices });
    }

    public Task<ProjectBinding> ResetAsync(ProjectBinding binding, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(binding);
        return Task.FromResult(binding with { FileSet = null });
    }

    private static bool Exists(LocalTargetBinding target) =>
        target.Kind == LocalTargetKind.UserSecrets || File.Exists(Path.Combine(Path.GetDirectoryName(target.ProjectPath) ?? ".", target.ResolvedFileName));
}
