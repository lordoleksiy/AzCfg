using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Core.UseCases;

namespace AzCfg.Ui.Tests.Application.Configuration;

/// <summary>A patchable <see cref="LocalTargetKind.AppSettings"/> target whose file can be read but never patched.</summary>
internal sealed class BlockedPatchableTarget(string reason) : IPatchableLocalTarget
{
    public int Patches { get; private set; }

    public LocalTargetKind Kind => LocalTargetKind.AppSettings;

    public bool CanHandle(ProjectInfo project) => true;

    public Task<LocalTargetOption> InspectAsync(LocalTargetBinding target, CancellationToken ct) => Task.FromResult(new LocalTargetOption(target, true, false));

    public Task<IReadOnlyList<LocalValue>> ReadAsync(LocalTargetBinding target, CancellationToken ct) => Task.FromResult<IReadOnlyList<LocalValue>>([new LocalValue("A", "1")]);

    public Task WriteAsync(LocalTargetBinding target, IReadOnlyList<LocalValue> values, CancellationToken ct) => throw new NotSupportedException();

    public Task EnsureGitIgnoredAsync(LocalTargetBinding target, CancellationToken ct) => Task.CompletedTask;

    public Task<LocalFileStamp> StampAsync(LocalTargetBinding target, CancellationToken ct) => Task.FromResult(new LocalFileStamp(target.ResolvedFileName, null));

    public Task<PatchCheck> CheckPatchAsync(LocalTargetBinding target, CancellationToken ct) => Task.FromResult(PatchCheck.Blocked(reason));

    public Task PatchAsync(LocalTargetBinding target, LocalPatch patch, CancellationToken ct)
    {
        Patches++;
        return Task.CompletedTask;
    }
}
