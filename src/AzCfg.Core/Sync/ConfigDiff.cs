namespace AzCfg.Core.Sync;

/// <summary>
/// The full 3-way diff; a UI uses this to compare local vs remote vs base. <see cref="LocalOnly"/> lists unmanaged keys of a
/// tracked <c>appsettings*.json</c> values target (ordinal), which are not in <see cref="Items"/> (ADR 0017 D3).
/// </summary>
public sealed record ConfigDiff(IReadOnlyList<DiffItem> Items)
{
    public IReadOnlyList<string> LocalOnly { get; init; } = [];
}
