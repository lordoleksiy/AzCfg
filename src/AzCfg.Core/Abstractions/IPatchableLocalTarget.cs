using AzCfg.Core.Model;

namespace AzCfg.Core.Abstractions;

/// <summary>
/// A local target that is edited in place instead of rewritten (ADR 0017 D4): <see cref="LocalTargetKind.AppSettings"/>.
/// The patch keeps formatting, comments, key order and <c>//@global</c> markers, and never touches keys it was not given.
/// Core calls <see cref="CheckPatchAsync"/> for every patchable target <b>before any write</b> of a pull, and blocks the pull
/// when one cannot be patched; <see cref="ILocalTarget.WriteAsync"/> of such a target throws <see cref="NotSupportedException"/>.
/// </summary>
public interface IPatchableLocalTarget : ILocalTarget
{
    /// <summary>Whether the file can be patched without losing content; a missing file can (it is created).</summary>
    Task<PatchCheck> CheckPatchAsync(LocalTargetBinding target, CancellationToken ct);

    /// <summary>
    /// Sets <see cref="LocalPatch.Set"/> (update in place, or append to the parent object; a new global key gets
    /// <c>//@global</c>) and removes <see cref="LocalPatch.Remove"/>; every other key stays byte-identical.
    /// Throws <see cref="InvalidOperationException"/> (file untouched) when the file cannot be patched.
    /// </summary>
    Task PatchAsync(LocalTargetBinding target, LocalPatch patch, CancellationToken ct);

    /// <summary>The current stamp of the target's file (ADR 0019); <see cref="LocalFileStamp.Hash"/> is <c>null</c> for a missing file.</summary>
    Task<LocalFileStamp> StampAsync(LocalTargetBinding target, CancellationToken ct);
}
