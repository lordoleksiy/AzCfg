using AzCfg.Ui.Application.State;

namespace AzCfg.Ui.Shared;

/// <summary>Default <see cref="IBasketFlow"/> until the Sync feature replaces it: changes nothing and returns <c>false</c>.</summary>
public sealed class NoOpBasketFlow : IBasketFlow
{
    public Task<bool> AddAsync(string projectId, string environment, SyncLane lane, IReadOnlyCollection<string> keys) => Task.FromResult(false);
}
