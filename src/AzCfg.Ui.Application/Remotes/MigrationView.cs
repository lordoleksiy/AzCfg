using AzCfg.Core.Migration;
using AzCfg.Core.Model;

namespace AzCfg.Ui.Application.Remotes;

/// <summary>The Migrate sub-view's data: every app setting of the workspace's remotes for <see cref="Environment"/>, ordered by remote then key.</summary>
public sealed record MigrationView(ConfigEnvironment Environment, IReadOnlyList<MigrationRow> Rows, IReadOnlyList<string> Hints, DateTimeOffset LoadedAt)
{
    public IReadOnlyList<MigrationRow> Group(MigrationClassification classification) => [.. Rows.Where(r => r.Classification == classification)];
}
