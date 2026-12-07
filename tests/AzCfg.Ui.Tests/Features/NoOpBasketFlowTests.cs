using AzCfg.Ui.Application.State;
using AzCfg.Ui.Shared;

namespace AzCfg.Ui.Tests.Features;

/// <summary>ADR 0021 D3: until the Sync feature replaces it, adding to the basket is refused.</summary>
public sealed class NoOpBasketFlowTests
{
    [Fact]
    public async Task AddAsync_ReturnsFalse() =>
        Assert.False(await new NoOpBasketFlow().AddAsync("p", "dev", SyncLane.Push, ["A"]));
}
