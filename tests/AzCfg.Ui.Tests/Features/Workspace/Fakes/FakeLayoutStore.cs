using AzCfg.Ui.Application.Layout;

namespace AzCfg.Ui.Tests.Features.Workspace.Fakes;

/// <summary>In-memory <see cref="ILayoutStore"/>; <see cref="Updates"/> counts writes.</summary>
internal sealed class FakeLayoutStore : ILayoutStore
{
    public UiLayout Layout { get; set; } = UiLayout.Empty;

    public int Updates { get; private set; }

    public Task<UiLayout> LoadAsync(CancellationToken ct) => Task.FromResult(Layout);

    public Task UpdateAsync(Func<UiLayout, UiLayout> change, CancellationToken ct)
    {
        Layout = change(Layout);
        Updates++;
        return Task.CompletedTask;
    }
}
