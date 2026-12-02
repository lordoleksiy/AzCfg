namespace AzCfg.Core.Model;

/// <param name="IsLibrary">
/// <c>true</c> when the project is not an application (class library or test project), so app-only local targets do not apply.
/// </param>
public sealed record ProjectInfo(
    string RepoPath,
    string CsprojPath,
    string Name,
    bool IsAzureFunctions,
    string? UserSecretsId,
    bool IsLibrary = false)
{
    /// <summary>
    /// Project kind for target conventions (ADR 0017 D7). The detector sets it (it alone can tell <see cref="ProjectKind.Web"/>);
    /// by default it follows the flags: Functions, else Library, else Worker.
    /// </summary>
    public ProjectKind Kind { get; init; } = IsAzureFunctions ? ProjectKind.Functions : IsLibrary ? ProjectKind.Library : ProjectKind.Worker;
}
