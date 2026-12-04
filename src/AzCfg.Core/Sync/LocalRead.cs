using AzCfg.Core.Duplicates;
using AzCfg.Core.Model;

namespace AzCfg.Core.Sync;

/// <summary>
/// The local targets as sync compares them: <see cref="Values"/> (managed keys only for a tracked <c>appsettings*.json</c>),
/// <see cref="Secrets"/> (empty when both targets are the same), the tracked file's unmanaged keys and warnings, and the
/// values file as read (<see cref="File"/>, to compute a patch) and <see cref="Included"/> files.
/// </summary>
internal sealed record LocalRead(
    IReadOnlyList<LocalValue> Values,
    IReadOnlyList<LocalValue> Secrets,
    IReadOnlyList<string> LocalOnly,
    IReadOnlyList<SyncWarning> Warnings,
    IReadOnlyList<LocalValue> File)
{
    /// <summary>The files the user included in the project file set and that exist (ADR 0020 D3), read for duplicate detection only; never synced.</summary>
    public IReadOnlyList<DuplicateFile> Included { get; init; } = [];
}
