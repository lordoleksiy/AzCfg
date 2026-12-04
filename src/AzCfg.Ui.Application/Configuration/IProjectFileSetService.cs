using AzCfg.Core.Model;

namespace AzCfg.Ui.Application.Configuration;

/// <summary>The project file set and its per-user overrides (ADR 0020 D2). Changes are stored in <c>ProjectBinding.FileSet</c> through the user state.</summary>
public interface IProjectFileSetService
{
    Task<ProjectFileSet> GetAsync(ProjectBinding binding, CancellationToken ct);

    /// <summary>Includes or excludes a non-bound file; a bound target cannot be excluded (<see cref="InvalidOperationException"/>). Returns the updated binding.</summary>
    Task<ProjectBinding> SetIncludedAsync(ProjectBinding binding, string fileName, bool included, CancellationToken ct);

    /// <summary>Clears the override (<c>FileSet = null</c>). Returns the updated binding.</summary>
    Task<ProjectBinding> ResetAsync(ProjectBinding binding, CancellationToken ct);
}
