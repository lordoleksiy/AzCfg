using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Core.UseCases;

namespace AzCfg.Core.Tests.Fakes;

/// <summary>
/// In-memory <see cref="IPatchableLocalTarget"/> (ADR 0017 D4) for an <see cref="LocalTargetKind.AppSettings"/> file: never safe
/// for secrets; <see cref="Contents"/> is the file (unmanaged keys included); a patch sets/removes only the keys it names.
/// <see cref="BlockReason"/> makes the file unpatchable. <see cref="WriteAsync"/> throws, as the real target does.
/// </summary>
internal sealed class FakePatchableLocalTarget(bool canHandle = true) : IPatchableLocalTarget
{
    public LocalTargetKind Kind => LocalTargetKind.AppSettings;

    public List<LocalValue> Contents { get; set; } = [];

    public List<(LocalTargetBinding Target, LocalPatch Patch)> Patches { get; } = [];

    public string? BlockReason { get; set; }

    /// <summary>
    /// When set, <see cref="PatchAsync"/> throws <see cref="InvalidOperationException"/> (file untouched) although
    /// <see cref="CheckPatchAsync"/> passed — as the real patcher does for a key that is an object in the file.
    /// </summary>
    public string? PatchFailure { get; set; }

    public bool CanHandle(ProjectInfo project) => canHandle;

    public Task<LocalTargetOption> InspectAsync(LocalTargetBinding target, CancellationToken ct) =>
        Task.FromResult(new LocalTargetOption(target, true, false));

    public List<LocalTargetBinding> EnsureGitIgnoredCalls { get; } = [];

    public Task EnsureGitIgnoredAsync(LocalTargetBinding target, CancellationToken ct)
    {
        EnsureGitIgnoredCalls.Add(target);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<LocalValue>> ReadAsync(LocalTargetBinding target, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<LocalValue>>([.. Contents]);

    public Task WriteAsync(LocalTargetBinding target, IReadOnlyList<LocalValue> values, CancellationToken ct) =>
        throw new NotSupportedException("A tracked appsettings file is patched, never rewritten.");

    public Task<LocalFileStamp> StampAsync(LocalTargetBinding target, CancellationToken ct) => Task.FromResult(new LocalFileStamp(target.ResolvedFileName, null));

    public Task<PatchCheck> CheckPatchAsync(LocalTargetBinding target, CancellationToken ct) =>
        Task.FromResult(BlockReason is null ? PatchCheck.Ok : PatchCheck.Blocked(BlockReason));

    public Task PatchAsync(LocalTargetBinding target, LocalPatch patch, CancellationToken ct)
    {
        if (BlockReason is not null)
        {
            throw new InvalidOperationException(BlockReason);
        }

        if (PatchFailure is not null)
        {
            throw new InvalidOperationException(PatchFailure);
        }

        Patches.Add((target, patch));
        foreach (var value in patch.Set)
        {
            var index = Contents.FindIndex(v => v.Key == value.Key);
            if (index >= 0)
            {
                Contents[index] = value;
            }
            else
            {
                Contents.Add(value);
            }
        }

        Contents.RemoveAll(v => patch.Remove.Contains(v.Key, StringComparer.Ordinal));
        return Task.CompletedTask;
    }
}
