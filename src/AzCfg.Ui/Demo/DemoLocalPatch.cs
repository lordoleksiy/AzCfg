using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;

namespace AzCfg.Ui.Demo;

/// <summary>Applies a <see cref="LocalPatch"/> in place when the target can patch, else by read-modify-write (the in-memory user-secrets of the demo).</summary>
internal static class DemoLocalPatch
{
    public static async Task ApplyAsync(ILocalTarget target, LocalTargetBinding binding, LocalPatch patch, CancellationToken ct)
    {
        if (target is IPatchableLocalTarget patchable)
        {
            await patchable.PatchAsync(binding, patch, ct);
            return;
        }

        var values = (await target.ReadAsync(binding, ct)).Where(v => !patch.Remove.Contains(v.Key, StringComparer.Ordinal) && patch.Set.All(s => s.Key != v.Key)).ToList();
        values.AddRange(patch.Set);
        await target.WriteAsync(binding, values, ct);
    }
}
