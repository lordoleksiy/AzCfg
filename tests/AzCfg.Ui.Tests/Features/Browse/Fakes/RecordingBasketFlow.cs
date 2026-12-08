using AzCfg.Ui.Application.State;
using AzCfg.Ui.Shared;

namespace AzCfg.Ui.Tests.Features.Browse.Fakes;

internal sealed class RecordingBasketFlow : IBasketFlow
{
    public List<(string Project, string Environment, SyncLane Lane, string[] Keys)> Adds { get; } = [];

    public Task<bool> AddAsync(string projectId, string environment, SyncLane lane, IReadOnlyCollection<string> keys)
    {
        Adds.Add((projectId, environment, lane, [.. keys]));
        return Task.FromResult(true);
    }
}
