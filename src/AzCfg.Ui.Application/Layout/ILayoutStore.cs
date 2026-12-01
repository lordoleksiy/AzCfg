namespace AzCfg.Ui.Application.Layout;

/// <summary>The persisted <see cref="UiLayout"/>; a missing or unreadable file reads as <see cref="UiLayout.Empty"/>.</summary>
public interface ILayoutStore
{
    Task<UiLayout> LoadAsync(CancellationToken ct);

    /// <summary>Reads, applies <paramref name="change"/> and writes atomically; calls are serialized per process.</summary>
    Task UpdateAsync(Func<UiLayout, UiLayout> change, CancellationToken ct);
}
