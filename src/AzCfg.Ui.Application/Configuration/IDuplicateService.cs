using AzCfg.Core.Duplicates;
using AzCfg.Core.Model;

namespace AzCfg.Ui.Application.Configuration;

/// <summary>Finds and resolves duplicate keys across the files of one runtime layer (ADR 0020 D3).</summary>
public interface IDuplicateService
{
    /// <summary>Reads every existing file of the project's file set and returns the duplicates, ordered by key (ordinal).</summary>
    Task<IReadOnlyList<LocalCopies>> FindAsync(ProjectBinding binding, CancellationToken ct);

    /// <summary>
    /// <c>DuplicatePlanner.Plan</c>, then: stamps of all files first, patches in plan order with <c>ExpectedStamp</c> (ADR 0019 D3).
    /// Throws <see cref="InvalidOperationException"/> (nothing written) for a secret into a tracked file or a stale stamp.
    /// </summary>
    Task ResolveAsync(ProjectBinding binding, DuplicateResolution resolution, CancellationToken ct);
}
