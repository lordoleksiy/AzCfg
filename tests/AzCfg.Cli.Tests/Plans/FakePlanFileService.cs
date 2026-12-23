using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Plans;
using AzCfg.Core.Sync;

namespace AzCfg.Cli.Tests.Plans;

/// <summary>Hand-written <see cref="IPlanFileService"/> for command tests: returns what the test set and records what the command asked.</summary>
internal sealed class FakePlanFileService : IPlanFileService
{
    public PlanFile? Made { get; set; }

    /// <summary>The check for the inputs given (<c>null</c> = none); default: <see cref="Check"/>.</summary>
    public Func<IReadOnlyDictionary<ScopedKey, PlanInput>?, PlanCheck>? CheckFor { get; set; }

    public PlanCheck? Check { get; set; }

    public PlanApplyResult? Applied { get; set; }

    public List<(string From, string To, PromoteOptions Options, IReadOnlyList<string>? Keys)> Transfers { get; } = [];

    public List<IReadOnlyList<PlanEdit>> Edits { get; } = [];

    public List<PlanFile> Checked { get; } = [];

    public List<IReadOnlyDictionary<ScopedKey, PlanInput>?> CheckInputs { get; } = [];

    public List<(IReadOnlySet<ScopedKey>? Selected, IReadOnlyDictionary<ScopedKey, PlanInput>? Inputs, ApplyOptions Options)> Applies { get; } = [];

    public Task<PlanFile> CreateTransferAsync(ProjectBinding binding, ConfigEnvironment from, ConfigEnvironment to, PromoteOptions options, IReadOnlyList<string>? keys, CancellationToken ct)
    {
        Transfers.Add((from.Name, to.Name, options, keys));
        return Task.FromResult(Made ?? throw new InvalidOperationException("No plan file set."));
    }

    public Task<PlanFile> CreateEditAsync(ProjectBinding binding, ConfigEnvironment env, IReadOnlyList<PlanEdit> edits, CancellationToken ct)
    {
        Edits.Add(edits);
        return Task.FromResult(Made ?? throw new InvalidOperationException("No plan file set."));
    }

    public Task<PlanCheck> CheckAsync(ProjectBinding binding, IReadOnlyList<ConfigEnvironment> environments, PlanFile file, IReadOnlyDictionary<ScopedKey, PlanInput>? inputs, CancellationToken ct)
    {
        Checked.Add(file);
        CheckInputs.Add(inputs is null ? null : new Dictionary<ScopedKey, PlanInput>(inputs));
        return Task.FromResult(CheckFor is { } f ? f(inputs) : Check ?? throw new InvalidOperationException("No check set."));
    }

    public Task<PlanApplyResult> ApplyAsync(ProjectBinding binding, IReadOnlyList<ConfigEnvironment> environments, PlanFile file, IReadOnlySet<ScopedKey>? selected, IReadOnlyDictionary<ScopedKey, PlanInput>? inputs, ApplyOptions options, CancellationToken ct)
    {
        Applies.Add((selected, inputs, options));
        return Task.FromResult(Applied ?? throw new InvalidOperationException("No apply result set."));
    }
}
