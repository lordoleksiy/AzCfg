using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Core.UseCases;

namespace AzCfg.Core.Tests.Fakes;

/// <summary>
/// In-memory <see cref="IPatchableLocalTarget"/> (ADR 0017 D4, ADR 0019): by default an <see cref="LocalTargetKind.AppSettings"/> file
/// that is never safe for secrets; another <paramref name="kind"/> (a JSON secrets or values file) is safe for secrets when
/// <paramref name="isSafeForSecrets"/>. <see cref="Contents"/> is the file (unmanaged keys included); a patch sets/removes only
/// the keys it names and honours <see cref="LocalPatch.ExpectedStamp"/> (the stamp is a hash of <see cref="Contents"/>, none when empty).
/// <see cref="BlockReason"/> makes the file unpatchable. <see cref="WriteAsync"/> throws for an existing file, as the real targets do
/// (and always for AppSettings).
/// </summary>
internal sealed class FakePatchableLocalTarget(bool canHandle = true, LocalTargetKind kind = LocalTargetKind.AppSettings, bool isSafeForSecrets = false) : IPatchableLocalTarget
{
    public LocalTargetKind Kind => kind;

    /// <summary>Files created by <see cref="WriteAsync"/> (a missing file only).</summary>
    public List<(LocalTargetBinding Target, IReadOnlyList<LocalValue> Values)> Writes { get; } = [];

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
        Task.FromResult(new LocalTargetOption(target, Contents.Count > 0, isSafeForSecrets));

    public List<LocalTargetBinding> EnsureGitIgnoredCalls { get; } = [];

    public Task EnsureGitIgnoredAsync(LocalTargetBinding target, CancellationToken ct)
    {
        EnsureGitIgnoredCalls.Add(target);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<LocalValue>> ReadAsync(LocalTargetBinding target, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<LocalValue>>([.. Contents]);

    public Task WriteAsync(LocalTargetBinding target, IReadOnlyList<LocalValue> values, CancellationToken ct)
    {
        if (Kind == LocalTargetKind.AppSettings)
        {
            throw new NotSupportedException("A tracked appsettings file is patched, never rewritten.");
        }

        if (Contents.Count > 0)
        {
            throw new InvalidOperationException($"{target.ResolvedFileName} exists; it is patched in place, never rewritten.");
        }

        Writes.Add((target, values));
        Contents = [.. values];
        return Task.CompletedTask;
    }

    public Task<LocalFileStamp> StampAsync(LocalTargetBinding target, CancellationToken ct) => Task.FromResult(Stamp(target));

    private LocalFileStamp Stamp(LocalTargetBinding target) =>
        new(target.ResolvedFileName, Contents.Count == 0 ? null : string.Join('|', Contents.Select(v => $"{v.Key}={v.Value}/{v.Scope}")));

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

        if (patch.ExpectedStamp is { } expected && expected != Stamp(target))
        {
            throw new InvalidOperationException($"{target.ResolvedFileName} changed outside azcfg; reload it before writing.");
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
