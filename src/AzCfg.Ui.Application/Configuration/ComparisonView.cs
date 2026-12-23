using AzCfg.Core.Model;
using AzCfg.Core.Sync;

namespace AzCfg.Ui.Application.Configuration;

public sealed record ComparisonView(ProjectBinding Binding, CompareSide Left, CompareSide Right, IReadOnlyList<CompareRow> Rows,
    int IgnoredCount, string LeftJson, string RightJson, DateTimeOffset LoadedAt)
{
    /// <summary>The secret values of the two environments were compared on request (it read the secrets, ADR 0024 D8).</summary>
    public bool SecretValuesCompared { get; init; }
}
