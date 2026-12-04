using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Core.UseCases;

namespace AzCfg.Ui.Tests.Application.Configuration;

/// <summary>
/// An in-memory patchable <see cref="LocalTargetKind.AppSettings"/> file with a hash guard like ADR 0019 D3: the stamp is the
/// version of the content, <see cref="EditOutsideAzcfg"/> changes both, a patch with a different expected stamp throws.
/// </summary>
internal sealed class StampedPatchableTarget : IPatchableLocalTarget
{
    private readonly List<LocalValue> _values = [new("A", "1")];
    private int _version;

    public int Patches { get; private set; }

    public LocalTargetKind Kind => LocalTargetKind.AppSettings;

    public IReadOnlyList<LocalValue> Values => _values;

    public bool CanHandle(ProjectInfo project) => true;

    /// <summary>Someone else edited the file: new content, new stamp.</summary>
    public void EditOutsideAzcfg(string key, string value)
    {
        _values.RemoveAll(v => v.Key == key);
        _values.Add(new(key, value));
        _version++;
    }

    public Task<LocalTargetOption> InspectAsync(LocalTargetBinding target, CancellationToken ct) => Task.FromResult(new LocalTargetOption(target, true, false));

    public Task<IReadOnlyList<LocalValue>> ReadAsync(LocalTargetBinding target, CancellationToken ct) => Task.FromResult<IReadOnlyList<LocalValue>>([.. _values]);

    public Task WriteAsync(LocalTargetBinding target, IReadOnlyList<LocalValue> values, CancellationToken ct) => throw new NotSupportedException();

    public Task EnsureGitIgnoredAsync(LocalTargetBinding target, CancellationToken ct) => Task.CompletedTask;

    public Task<LocalFileStamp> StampAsync(LocalTargetBinding target, CancellationToken ct) => Task.FromResult(Stamp(target));

    public Task<PatchCheck> CheckPatchAsync(LocalTargetBinding target, CancellationToken ct) => Task.FromResult(PatchCheck.Ok);

    public Task PatchAsync(LocalTargetBinding target, LocalPatch patch, CancellationToken ct)
    {
        if (patch.ExpectedStamp is { } expected && expected.Hash != Stamp(target).Hash)
        {
            throw new InvalidOperationException($"{target.ResolvedFileName} changed since it was read.");
        }

        _values.RemoveAll(v => patch.Remove.Contains(v.Key) || patch.Set.Any(s => s.Key == v.Key));
        _values.AddRange(patch.Set);
        Patches++;
        _version++;
        return Task.CompletedTask;
    }

    private LocalFileStamp Stamp(LocalTargetBinding target) => new(target.ResolvedFileName, $"v{_version}");
}
