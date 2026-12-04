using AzCfg.Core.Abstractions;
using AzCfg.Core.Duplicates;
using AzCfg.Core.Model;

namespace AzCfg.Ui.Application.Configuration;

/// <summary>
/// <see cref="IDuplicateService"/> (ADR 0020 D3). Reads every existing, non-excluded file of the project file set; resolving runs
/// <see cref="DuplicatePlanner"/> and writes with <see cref="IPatchableLocalTarget"/> only after every file passed the stamp and patch checks
/// (a stale stamp or an unpatchable file aborts before the first write). Values are only passed as <see cref="LocalValue"/>s, never logged.
/// </summary>
internal sealed class DuplicateService(IProjectFileSetService fileSets, LocalTargetAccess access) : IDuplicateService
{
    public async Task<IReadOnlyList<LocalCopies>> FindAsync(ProjectBinding binding, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(binding);

        var set = await fileSets.GetAsync(binding, ct);
        List<DuplicateFile> files = [];
        foreach (var entry in Active(set))
        {
            files.Add(new(entry.Target, await access.ReadAsync(entry.Target, ct)));
        }

        return DuplicateDetector.Find(binding, files);
    }

    public async Task ResolveAsync(ProjectBinding binding, DuplicateResolution resolution, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(resolution);

        // Stamps first: the ones azcfg knows from its last read (else fresh), so a change since the view was read is caught.
        var set = await fileSets.GetAsync(binding, ct);
        var active = Active(set).ToList();
        Dictionary<LocalTargetBinding, LocalFileStamp?> stamps = [];
        foreach (var entry in active)
        {
            stamps[entry.Target] = await access.ExpectedStampAsync(entry.Target, ct);
        }

        List<DuplicateFile> files = [];
        foreach (var entry in active)
        {
            files.Add(new(entry.Target, await access.For(entry.Target).ReadAsync(entry.Target, ct)));
        }

        var copies = DuplicateDetector.Find(binding, files).FirstOrDefault(c => string.Equals(c.Key, resolution.Key, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"'{resolution.Key}' is not duplicated in the project files.");
        var group = DuplicateDetector.GroupOf(binding, copies.Copies[0].Target);
        var plan = DuplicatePlanner.Plan(
            copies,
            resolution,
            [.. set.Files
                .Where(e => e.Role != ProjectFileRole.Excluded && (e.Exists || e.Role is ProjectFileRole.ValuesTarget or ProjectFileRole.SecretsTarget))
                .Select(e => e.Target)
                .Where(t => DuplicateDetector.GroupOf(binding, t) == group)]);

        var patchables = new List<(DuplicatePatch Step, IPatchableLocalTarget Target)>();
        foreach (var step in plan)
        {
            if (access.For(step.Target) is not IPatchableLocalTarget patchable)
            {
                throw new InvalidOperationException($"{step.Target.ResolvedFileName} cannot be edited in place.");
            }

            patchables.Add((step, patchable));
        }

        foreach (var (step, patchable) in patchables)
        {
            if (stamps.GetValueOrDefault(step.Target) is { } expected && (await patchable.StampAsync(step.Target, ct)).Hash != expected.Hash)
            {
                throw new LocalFileChangedException(expected.FileName);
            }

            var check = await patchable.CheckPatchAsync(step.Target, ct);
            if (!check.CanPatch)
            {
                throw new InvalidOperationException(check.Reason ?? $"{step.Target.ResolvedFileName} cannot be edited in place.");
            }
        }

        foreach (var (step, patchable) in patchables)
        {
            await patchable.PatchAsync(step.Target, step.Patch with { ExpectedStamp = stamps.GetValueOrDefault(step.Target) }, ct);
            await access.RecordWrittenAsync(step.Target, ct);
        }
    }

    private static IEnumerable<ProjectFileEntry> Active(ProjectFileSet set) =>
        set.Files.Where(f => f.Exists && f.Role != ProjectFileRole.Excluded);
}
