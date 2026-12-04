using AzCfg.Core.Duplicates;
using AzCfg.Core.Model;
using AzCfg.Ui.Application.Configuration;

namespace AzCfg.Ui.Tests.Features.Browse.Fakes;

/// <summary>Records <see cref="ResolveAsync"/>; <see cref="Failure"/> is thrown instead when set.</summary>
internal sealed class RecordingDuplicateService : IDuplicateService
{
    public List<DuplicateResolution> Resolved { get; } = [];

    public Exception? Failure { get; set; }

    public Task<IReadOnlyList<LocalCopies>> FindAsync(ProjectBinding binding, CancellationToken ct) => Task.FromResult<IReadOnlyList<LocalCopies>>([]);

    public Task ResolveAsync(ProjectBinding binding, DuplicateResolution resolution, CancellationToken ct)
    {
        if (Failure is { } failure)
        {
            throw failure;
        }

        Resolved.Add(resolution);
        return Task.CompletedTask;
    }
}
