using AzCfg.Ui.Application.PlanReview;

namespace AzCfg.Ui.Tests.Application.PlanReview;

internal sealed class StubLoader(Func<PlanFileLoad> load) : IPlanFileLoader
{
    public List<(string Path, string? PreferPath)> Loads { get; } = [];

    public Task<PlanFileLoad> LoadAsync(string path, string? preferPath, CancellationToken ct)
    {
        Loads.Add((path, preferPath));
        return Task.FromResult(load());
    }
}
