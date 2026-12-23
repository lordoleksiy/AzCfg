using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Plans;
using AzCfg.Core.Sync;

namespace AzCfg.Ui.Tests.Application.PlanReview;

/// <summary>Hand-written <see cref="IPlanFileService"/>: answers what the test sets and records every call (never a typed value).</summary>
internal sealed class FakePlanFileService : IPlanFileService
{
    public Func<PlanFile, IReadOnlyDictionary<ScopedKey, PlanInput>?, PlanCheck> OnCheck { get; set; } = (_, _) => PlanFixtures.Check();

    public Func<IReadOnlySet<ScopedKey>?, PlanApplyResult>? OnApply { get; set; }

    public PlanFile? Transfer { get; set; }

    public List<(PlanFile File, IReadOnlyDictionary<ScopedKey, PlanInput> Inputs)> Checks { get; } = [];

    public List<(PlanFile File, IReadOnlySet<ScopedKey>? Selected, IReadOnlyDictionary<ScopedKey, PlanInput> Inputs, ApplyOptions Options)> Applies { get; } = [];

    public List<(ConfigEnvironment From, ConfigEnvironment To, PromoteOptions Options)> Transfers { get; } = [];

    public Task<PlanFile> CreateTransferAsync(ProjectBinding binding, ConfigEnvironment from, ConfigEnvironment to, PromoteOptions options, IReadOnlyList<string>? keys, CancellationToken ct)
    {
        Transfers.Add((from, to, options));
        return Task.FromResult(Transfer ?? PlanFixtures.File());
    }

    public Task<PlanFile> CreateEditAsync(ProjectBinding binding, ConfigEnvironment env, IReadOnlyList<PlanEdit> edits, CancellationToken ct) => throw new NotSupportedException();

    public Task<PlanCheck> CheckAsync(ProjectBinding binding, IReadOnlyList<ConfigEnvironment> environments, PlanFile file, IReadOnlyDictionary<ScopedKey, PlanInput>? inputs, CancellationToken ct)
    {
        Checks.Add((file, new Dictionary<ScopedKey, PlanInput>(inputs ?? new Dictionary<ScopedKey, PlanInput>())));
        return Task.FromResult(OnCheck(file, inputs));
    }

    public Task<PlanApplyResult> ApplyAsync(
        ProjectBinding binding, IReadOnlyList<ConfigEnvironment> environments, PlanFile file, IReadOnlySet<ScopedKey>? selected,
        IReadOnlyDictionary<ScopedKey, PlanInput>? inputs, ApplyOptions options, CancellationToken ct)
    {
        Applies.Add((file, selected, new Dictionary<ScopedKey, PlanInput>(inputs ?? new Dictionary<ScopedKey, PlanInput>()), options));
        return Task.FromResult(OnApply?.Invoke(selected) ?? new PlanApplyResult(OnCheck(file, inputs), new ApplyResult(selected?.Count ?? 0, [])));
    }
}
