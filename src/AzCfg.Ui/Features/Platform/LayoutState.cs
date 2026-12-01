using AzCfg.Ui.Application.Layout;

namespace AzCfg.Ui.Features.Platform;

/// <summary>
/// Sidebar and inspector visibility and widths of one circuit (§2.2, §2.11). The viewport is only known to CSS, so each
/// pane has two flags: <c>…Visible</c> applies on wide viewports (sidebar ≥ 1024 px, inspector ≥ 1280 px), <c>…OverlayOpen</c>
/// on narrower ones where the pane is a drawer that starts closed. A toggle flips both, so it does the expected thing at any width.
/// With an <see cref="ILayoutStore"/> the widths are restored by <see cref="LoadAsync"/> (the workbench calls it once) and every
/// changed width is saved; a failed save keeps the width for this circuit only.
/// </summary>
public sealed class LayoutState(ILayoutStore? store = null)
{
    public const int SidebarMin = 200;
    public const int SidebarMax = 480;
    public const int InspectorMin = 260;
    public const int InspectorMax = 560;

    private bool _loaded;

    public bool SidebarVisible { get; private set; } = true;

    public bool SidebarOverlayOpen { get; private set; }

    public bool InspectorVisible { get; private set; } = true;

    public bool InspectorOverlayOpen { get; private set; }

    public int SidebarWidth { get; private set; } = 280;

    public int InspectorWidth { get; private set; } = 340;

    public event Action? Changed;

    /// <summary>Applies the saved widths (clamped) once per circuit; no-op without a store.</summary>
    public async Task LoadAsync(CancellationToken ct)
    {
        if (store is null || _loaded)
        {
            return;
        }

        _loaded = true;
        UiLayout layout;
        try
        {
            layout = await store.LoadAsync(ct);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return;
        }

        if (layout.SidebarWidth is null && layout.InspectorWidth is null)
        {
            return;
        }

        SidebarWidth = layout.SidebarWidth is { } sidebar ? Math.Clamp(sidebar, SidebarMin, SidebarMax) : SidebarWidth;
        InspectorWidth = layout.InspectorWidth is { } inspector ? Math.Clamp(inspector, InspectorMin, InspectorMax) : InspectorWidth;
        Changed?.Invoke();
    }

    public void ToggleSidebar()
    {
        SidebarVisible = !SidebarVisible;
        SidebarOverlayOpen = !SidebarOverlayOpen;
        Changed?.Invoke();
    }

    public void ToggleInspector()
    {
        InspectorVisible = !InspectorVisible;
        InspectorOverlayOpen = !InspectorOverlayOpen;
        Changed?.Invoke();
    }

    public void SetSidebarWidth(int width)
    {
        var clamped = Math.Clamp(width, SidebarMin, SidebarMax);
        var changed = clamped != SidebarWidth;
        SidebarWidth = clamped;
        Changed?.Invoke();
        if (changed)
        {
            Save(l => l.WithSidebarWidth(clamped));
        }
    }

    public void SetInspectorWidth(int width)
    {
        var clamped = Math.Clamp(width, InspectorMin, InspectorMax);
        var changed = clamped != InspectorWidth;
        InspectorWidth = clamped;
        Changed?.Invoke();
        if (changed)
        {
            Save(l => l.WithInspectorWidth(clamped));
        }
    }

    private void Save(Func<UiLayout, UiLayout> change)
    {
        if (store is not null)
        {
            _ = SaveAsync(store, change);
        }
    }

    private static async Task SaveAsync(ILayoutStore store, Func<UiLayout, UiLayout> change)
    {
        try
        {
            await store.UpdateAsync(change, CancellationToken.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The layout is a convenience: the width stays for this circuit only.
        }
    }
}
