using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;

namespace AzCfg.Ui.Demo;

/// <summary>
/// The demo's <see cref="IProjectSourceProbe"/> (ADR 0017 D7): the sample projects have no <c>*.cs</c> files, so a real text search
/// would report every bound <c>appsettings.local.json</c> as not loaded. The demo apps are taken to load their local JSON files
/// (as a real <c>AddJsonFile("appsettings.local.json", optional: true)</c> would), so Problems shows only the intended findings.
/// </summary>
public sealed class DemoProjectSourceProbe : IProjectSourceProbe
{
    public Task<bool> ReferencesFileAsync(ProjectInfo project, string fileName, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        return Task.FromResult(!project.IsLibrary && fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
    }
}
