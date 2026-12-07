using AzCfg.Ui.Application.State;

namespace AzCfg.Ui.Shared;

/// <summary>
/// Add keys to a Sync basket lane from another feature (ADR 0021 D3: File lens gutter, Tree, inspector). Implemented by the Sync
/// feature, which validates the lane (Push and Pull only for the active environment, AD-8); the default <see cref="NoOpBasketFlow"/> refuses.
/// </summary>
public interface IBasketFlow
{
    /// <summary><c>true</c> when the keys were added to the basket of <paramref name="environment"/> and <paramref name="lane"/>.</summary>
    Task<bool> AddAsync(string projectId, string environment, SyncLane lane, IReadOnlyCollection<string> keys);
}
