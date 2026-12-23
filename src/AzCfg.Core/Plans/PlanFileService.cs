using AzCfg.Core.Abstractions;
using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;

namespace AzCfg.Core.Plans;

/// <summary>See <see cref="IPlanFileService"/>.</summary>
public sealed class PlanFileService(IConfigStore store, ISecretStore secrets, TimeProvider? time = null) : IPlanFileService
{
    public Task<PlanFile> CreateTransferAsync(ProjectBinding binding, ConfigEnvironment from, ConfigEnvironment to, PromoteOptions options, IReadOnlyList<string>? keys, CancellationToken ct) =>
        throw new NotImplementedException($"{store}{secrets}{time}");

    public Task<PlanFile> CreateEditAsync(ProjectBinding binding, ConfigEnvironment env, IReadOnlyList<PlanEdit> edits, CancellationToken ct) =>
        throw new NotImplementedException();

    public Task<PlanCheck> CheckAsync(ProjectBinding binding, IReadOnlyList<ConfigEnvironment> environments, PlanFile file, IReadOnlyDictionary<ScopedKey, PlanInput>? inputs, CancellationToken ct) =>
        throw new NotImplementedException();

    public Task<PlanApplyResult> ApplyAsync(
        ProjectBinding binding,
        IReadOnlyList<ConfigEnvironment> environments,
        PlanFile file,
        IReadOnlySet<ScopedKey>? selected,
        IReadOnlyDictionary<ScopedKey, PlanInput>? inputs,
        ApplyOptions options,
        CancellationToken ct) => throw new NotImplementedException();
}
