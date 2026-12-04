using AzCfg.Core.Abstractions;
using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.UseCases;

namespace AzCfg.Cli.Tests.Scenario;

/// <summary>
/// In-memory git-tracked <c>appsettings*.json</c> (<see cref="LocalTargetKind.AppSettings"/>, ADR 0017) for scenarios: one file
/// (<see cref="Contents"/>, unmanaged keys included), never safe for secrets, patched in place — a patch sets/appends and removes
/// only the keys it names (validated as nested JSON); <see cref="WriteAsync"/> throws like the real target. <see cref="BlockReason"/>
/// makes the file unpatchable. Stands in for the real patcher (agent S2d) until Phase C.
/// </summary>
public sealed class InMemoryAppSettingsTarget : IPatchableLocalTarget
{
    public LocalTargetKind Kind => LocalTargetKind.AppSettings;

    public List<LocalValue> Contents { get; } = [];

    public int Patches { get; private set; }

    public string? BlockReason { get; set; }

    public string? Local(string key) => Contents.FirstOrDefault(v => v.Key == key)?.Value;

    public void SetLocal(string key, string value)
    {
        var index = Contents.FindIndex(v => v.Key == key);
        if (index >= 0)
            Contents[index] = Contents[index] with { Value = value };
        else
            Contents.Add(new(key, value));
    }

    public bool CanHandle(ProjectInfo project) => true;

    public Task<LocalTargetOption> InspectAsync(LocalTargetBinding target, CancellationToken ct) =>
        Task.FromResult(new LocalTargetOption(target, Contents.Count > 0, IsSafeForSecrets: false));

    public Task EnsureGitIgnoredAsync(LocalTargetBinding target, CancellationToken ct) =>
        throw new InvalidOperationException("A tracked appsettings file is never git-ignored.");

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

        List<LocalValue> next = [.. Contents];
        foreach (var value in patch.Set)
        {
            var index = next.FindIndex(v => v.Key == value.Key);
            if (index >= 0)
                next[index] = value;
            else
                next.Add(value);
        }

        next.RemoveAll(v => patch.Remove.Contains(v.Key, StringComparer.Ordinal));
        _ = JsonProjection.ToNestedJson(next);
        Contents.Clear();
        Contents.AddRange(next);
        Patches++;
        return Task.CompletedTask;
    }
}
