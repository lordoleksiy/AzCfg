using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;

namespace AzCfg.Ui.Application.Configuration;

/// <summary>
/// Immediate local edits (AD-5): reads the target(s), changes one key and rewrites only the target(s) that changed. The key's
/// scope marker is kept; a secret is written only to a secrets target that is safe for secrets.
/// </summary>
internal sealed class LocalValuesService(LocalTargetAccess access) : ILocalValuesService
{
    public Task SetPlainAsync(ProjectBinding binding, string key, string value, CancellationToken ct) =>
        SetAsync(binding, key, value, toSecrets: false, ct);

    public async Task SetSecretAsync(ProjectBinding binding, string key, SecretString value, CancellationToken ct)
    {
        var option = await access.For(binding.SecretsTarget).InspectAsync(binding.SecretsTarget, ct);
        if (!option.IsSafeForSecrets)
        {
            throw new InvalidOperationException($"{binding.SecretsTarget.Kind} target is not safe for secrets.");
        }

        await SetAsync(binding, key, value.Reveal(), toSecrets: true, ct);
    }

    public async Task RemoveAsync(ProjectBinding binding, string key, CancellationToken ct)
    {
        var files = await ReadAsync(binding, ct);
        await WriteAllAsync([.. files.Where(f => f.Values.RemoveAll(v => v.Key == key) > 0)], ct);
    }

    public async Task SetScopeAsync(ProjectBinding binding, string key, ConfigScope scope, CancellationToken ct)
    {
        var files = await ReadAsync(binding, ct);
        var file = files.FirstOrDefault(f => f.Values.Exists(v => v.Key == key))
            ?? throw new InvalidOperationException($"Key '{key}' is not in a local target.");
        file.Values[file.Values.FindIndex(v => v.Key == key)] = file.Values.First(v => v.Key == key) with { Scope = scope };
        await WriteAllAsync([file], ct);
    }

    private async Task SetAsync(ProjectBinding binding, string key, string value, bool toSecrets, CancellationToken ct)
    {
        var files = await ReadAsync(binding, ct);
        var destination = toSecrets ? files[^1] : files[0];
        var scope = files.SelectMany(f => f.Values).FirstOrDefault(v => v.Key == key)?.Scope ?? ConfigScope.Service;
        var changed = files.Where(f => f != destination && f.Values.RemoveAll(v => v.Key == key) > 0).ToList();
        var index = destination.Values.FindIndex(v => v.Key == key);
        var entry = new LocalValue(key, value, scope);
        if (index >= 0)
        {
            destination.Values[index] = entry;
        }
        else
        {
            destination.Values.Add(entry);
        }

        await WriteAllAsync([.. changed.Append(destination)], ct);
    }

    /// <summary>Values file first, secrets file last (the same single file when the targets are shared).</summary>
    private async Task<List<TargetFile>> ReadAsync(ProjectBinding binding, CancellationToken ct)
    {
        List<TargetFile> files = [await ReadFileAsync(binding.ValuesTarget, ct)];
        if (binding.ValuesTarget != binding.SecretsTarget)
        {
            files.Add(await ReadFileAsync(binding.SecretsTarget, ct));
        }

        return files;
    }

    /// <summary>The stamp azcfg knows (the view's, else a fresh one) is taken before the content is read, so a change in between is caught at write time.</summary>
    private async Task<TargetFile> ReadFileAsync(LocalTargetBinding target, CancellationToken ct)
    {
        var expected = await access.ExpectedStampAsync(target, ct);
        var values = await access.For(target).ReadAsync(target, ct);
        return new(target, [.. values]) { Stamp = expected };
    }

    /// <summary>
    /// Writes the changed files. A patchable target (ADR 0017 D4) is patched in place, only the touched keys, after every such
    /// target passed <see cref="IPatchableLocalTarget.CheckPatchAsync"/> (its reason is the error); others are rewritten.
    /// </summary>
    private async Task WriteAllAsync(IReadOnlyList<TargetFile> files, CancellationToken ct)
    {
        foreach (var file in files.Where(f => access.For(f.Target) is IPatchableLocalTarget))
        {
            if (file.Stamp is { } expected && await access.CurrentStampAsync(file.Target, ct) is { } current && current.Hash != expected.Hash)
            {
                throw new LocalFileChangedException(expected.FileName);
            }

            var check = await ((IPatchableLocalTarget)access.For(file.Target)).CheckPatchAsync(file.Target, ct);
            if (!check.CanPatch)
            {
                throw new InvalidOperationException(check.Reason ?? $"{file.Target.ResolvedFileName} cannot be edited in place.");
            }
        }

        foreach (var file in files)
        {
            var target = access.For(file.Target);
            if (target is IPatchableLocalTarget patchable)
            {
                await patchable.PatchAsync(file.Target, file.Patch(), ct);
                await access.RecordWrittenAsync(file.Target, ct);
            }
            else
            {
                await target.WriteAsync(file.Target, file.Values, ct);
            }
        }
    }

    private sealed record TargetFile(LocalTargetBinding Target, List<LocalValue> Values)
    {
        private readonly IReadOnlyList<LocalValue> _original = [.. Values];

        public LocalFileStamp? Stamp { get; init; }

        public LocalPatch Patch() => new(
            [.. Values.Where(v => !_original.Contains(v))],
            [.. _original.Select(o => o.Key).Where(k => !Values.Exists(v => v.Key == k))])
        {
            ExpectedStamp = Stamp,
        };
    }
}
