using AzCfg.Core.Model;

namespace AzCfg.Core.Abstractions;

/// <summary>Looks into a project's source for health checks (ADR 0017 D7, <c>LocalTargetNotLoaded</c>).</summary>
public interface IProjectSourceProbe
{
    /// <summary>
    /// Whether any <c>*.cs</c> file of the project (its folder, skipping <c>bin</c>/<c>obj</c> and dot-folders) mentions
    /// <paramref name="fileName"/> (case-insensitive text search). Never returns file contents.
    /// </summary>
    Task<bool> ReferencesFileAsync(ProjectInfo project, string fileName, CancellationToken ct);
}
