using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;

namespace AzCfg.Ui.Application.Configuration;

/// <summary>Picks the <see cref="ILocalTarget"/> of a binding like Core does and reads both targets of a project.</summary>
internal sealed class LocalTargetAccess(IEnumerable<ILocalTarget> targets, LocalStampStore stamps)
{
    public ILocalTarget For(LocalTargetBinding target) => targets.First(t => t.Kind == target.Kind);

    /// <summary>
    /// Reads <paramref name="target"/> and records its stamp (taken before the read, so a change in between is caught later); a
    /// target that is not patchable has no stamp.
    /// </summary>
    public async Task<IReadOnlyList<LocalValue>> ReadAsync(LocalTargetBinding target, CancellationToken ct)
    {
        if (For(target) is IPatchableLocalTarget patchable)
        {
            stamps.Set(target, await patchable.StampAsync(target, ct));
        }

        return await For(target).ReadAsync(target, ct);
    }

    /// <summary>The stamp recorded by the last read or write of <paramref name="target"/>, else a fresh one; <c>null</c> for a target that is not patchable.</summary>
    public async Task<LocalFileStamp?> ExpectedStampAsync(LocalTargetBinding target, CancellationToken ct) =>
        For(target) is not IPatchableLocalTarget patchable ? null : stamps.Get(target) ?? await RecordAsync(patchable, target, ct);

    /// <summary>The file's current stamp (not recorded); <c>null</c> for a target that is not patchable.</summary>
    public async Task<LocalFileStamp?> CurrentStampAsync(LocalTargetBinding target, CancellationToken ct) =>
        For(target) is IPatchableLocalTarget patchable ? await patchable.StampAsync(target, ct) : null;

    /// <summary>Records the file's stamp after azcfg wrote it.</summary>
    public async Task RecordWrittenAsync(LocalTargetBinding target, CancellationToken ct)
    {
        if (For(target) is IPatchableLocalTarget patchable)
        {
            await RecordAsync(patchable, target, ct);
        }
    }

    private async Task<LocalFileStamp> RecordAsync(IPatchableLocalTarget patchable, LocalTargetBinding target, CancellationToken ct)
    {
        var stamp = await patchable.StampAsync(target, ct);
        stamps.Set(target, stamp);
        return stamp;
    }

    /// <summary>Values target first, then the secrets target; a shared target is read once.</summary>
    public async Task<IReadOnlyList<SourcedLocalValue>> ReadAllAsync(ProjectBinding binding, CancellationToken ct)
    {
        var values = await ReadAsync(binding.ValuesTarget, ct);
        var secrets = binding.ValuesTarget == binding.SecretsTarget ? [] : await ReadAsync(binding.SecretsTarget, ct);
        return [.. values.Select(v => new SourcedLocalValue(v, binding.ValuesTarget)), .. secrets.Select(v => new SourcedLocalValue(v, binding.SecretsTarget))];
    }

    public static Dictionary<string, SourcedLocalValue> ByKey(IEnumerable<SourcedLocalValue> values)
    {
        var map = new Dictionary<string, SourcedLocalValue>(StringComparer.Ordinal);
        foreach (var value in values)
        {
            map.TryAdd(value.Value.Key, value);
        }

        return map;
    }
}
