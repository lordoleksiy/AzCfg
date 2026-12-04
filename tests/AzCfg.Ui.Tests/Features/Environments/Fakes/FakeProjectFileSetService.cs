using AzCfg.Core.Model;
using AzCfg.Ui.Application.Configuration;

namespace AzCfg.Ui.Tests.Features.Environments.Fakes;

/// <summary>A file set of the bound targets plus the <see cref="Files"/> given; records changes and applies them to <see cref="ProjectBinding.FileSet"/>.</summary>
internal sealed class FakeProjectFileSetService : IProjectFileSetService
{
    public List<string> Calls { get; } = [];

    /// <summary>Extra non-bound files, by file name (existing on disk).</summary>
    public IReadOnlyList<string> Files { get; set; } = [];

    public Task<ProjectFileSet> GetAsync(ProjectBinding binding, CancellationToken ct)
    {
        List<ProjectFileEntry> files = [new(binding.ValuesTarget, ProjectFileRole.ValuesTarget, true)];
        if (binding.SecretsTarget != binding.ValuesTarget)
        {
            files.Add(new ProjectFileEntry(binding.SecretsTarget, ProjectFileRole.SecretsTarget, true));
        }

        foreach (var name in Files)
        {
            var included = binding.FileSet?.FirstOrDefault(c => c.FileName == name)?.Included ?? true;
            files.Add(new ProjectFileEntry(
                new LocalTargetBinding(LocalTargetKind.AppSettings, binding.ValuesTarget.ProjectPath, LocalFileFormat.NestedJson, name == "appsettings.json" ? null : name),
                included ? ProjectFileRole.Included : ProjectFileRole.Excluded,
                true));
        }

        return Task.FromResult(new ProjectFileSet(files, binding.FileSet is null));
    }

    public Task<ProjectBinding> SetIncludedAsync(ProjectBinding binding, string fileName, bool included, CancellationToken ct)
    {
        Calls.Add($"SetIncluded {fileName} {included}");
        return Task.FromResult(binding with { FileSet = [new ProjectFileChoice(fileName, included)] });
    }

    public Task<ProjectBinding> ResetAsync(ProjectBinding binding, CancellationToken ct)
    {
        Calls.Add("Reset");
        return Task.FromResult(binding with { FileSet = null });
    }
}
