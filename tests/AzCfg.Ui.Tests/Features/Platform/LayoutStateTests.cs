using AzCfg.Ui.Application.Layout;
using AzCfg.Ui.Features.Platform;
using AzCfg.Ui.Tests.Components.KeyTree;

namespace AzCfg.Ui.Tests.Features.Platform;

public sealed class LayoutStateTests
{
    [Fact]
    public void New_HasVisibleDefaultPanesWithPlanWidths()
    {
        var layout = new LayoutState();
        Assert.True(layout.SidebarVisible);
        Assert.True(layout.InspectorVisible);
        Assert.False(layout.SidebarOverlayOpen);
        Assert.Equal((280, 340), (layout.SidebarWidth, layout.InspectorWidth));
    }

    [Fact]
    public void ToggleSidebar_FlipsWideAndOverlayFlags()
    {
        var layout = new LayoutState();
        layout.ToggleSidebar();
        Assert.False(layout.SidebarVisible);
        Assert.True(layout.SidebarOverlayOpen);
        layout.ToggleSidebar();
        Assert.True(layout.SidebarVisible);
        Assert.False(layout.SidebarOverlayOpen);
    }

    [Fact]
    public void ToggleInspector_FlipsWideAndOverlayFlags()
    {
        var layout = new LayoutState();
        layout.ToggleInspector();
        Assert.False(layout.InspectorVisible);
        Assert.True(layout.InspectorOverlayOpen);
    }

    [Theory]
    [InlineData(50, LayoutState.SidebarMin)]
    [InlineData(300, 300)]
    [InlineData(9999, LayoutState.SidebarMax)]
    public void SetSidebarWidth_ClampsToPlanRange(int requested, int expected)
    {
        var layout = new LayoutState();
        layout.SetSidebarWidth(requested);
        Assert.Equal(expected, layout.SidebarWidth);
    }

    [Theory]
    [InlineData(50, LayoutState.InspectorMin)]
    [InlineData(9999, LayoutState.InspectorMax)]
    public void SetInspectorWidth_ClampsToPlanRange(int requested, int expected)
    {
        var layout = new LayoutState();
        layout.SetInspectorWidth(requested);
        Assert.Equal(expected, layout.InspectorWidth);
    }

    [Fact]
    public void Toggle_RaisesChanged()
    {
        var layout = new LayoutState();
        var raised = 0;
        layout.Changed += () => raised++;
        layout.ToggleSidebar();
        layout.SetInspectorWidth(300);
        Assert.Equal(2, raised);
    }

    [Fact]
    public async Task LoadAsync_AppliesSavedWidthsClampedAndRaisesChanged()
    {
        var store = new FakeLayoutStore { Layout = UiLayout.Empty.WithSidebarWidth(320).WithInspectorWidth(9999) };
        var layout = new LayoutState(store);
        var raised = 0;
        layout.Changed += () => raised++;
        await layout.LoadAsync(CancellationToken.None);
        Assert.Equal((320, LayoutState.InspectorMax), (layout.SidebarWidth, layout.InspectorWidth));
        Assert.Equal(1, raised);
        Assert.Equal(0, store.Updates);
    }

    [Fact]
    public async Task LoadAsync_NothingSaved_KeepsDefaults()
    {
        var layout = new LayoutState(new FakeLayoutStore());
        await layout.LoadAsync(CancellationToken.None);
        Assert.Equal((280, 340), (layout.SidebarWidth, layout.InspectorWidth));
    }

    [Fact]
    public void SetWidths_SaveTheClampedValues()
    {
        var store = new FakeLayoutStore();
        var layout = new LayoutState(store);
        layout.SetSidebarWidth(9999);
        layout.SetInspectorWidth(300);
        Assert.Equal((LayoutState.SidebarMax, 300), (store.Layout.SidebarWidth, store.Layout.InspectorWidth));
    }

    [Fact]
    public void SetWidth_Unchanged_DoesNotSave()
    {
        var store = new FakeLayoutStore();
        var layout = new LayoutState(store);
        layout.SetSidebarWidth(280);
        Assert.Equal(0, store.Updates);
    }
}
