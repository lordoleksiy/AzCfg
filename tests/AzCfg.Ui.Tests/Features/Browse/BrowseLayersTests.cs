using AzCfg.Core.Layers;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Configuration;
using AzCfg.Ui.Application.Security;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Features.Browse;
using AzCfg.Ui.Features.Project;
using AzCfg.Ui.Shared;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using static AzCfg.Ui.Tests.Features.Browse.BrowseFixtures;

namespace AzCfg.Ui.Tests.Features.Browse;

/// <summary>S2c (ADR 0017 D6): the inspector's Layers section, the runtime-environment picker and the Layers filter of Browse.</summary>
public sealed class BrowseLayersTests : BrowseContext
{
    private const string Sentinel = "AZCFG-TEST-SECRET-7f3a";

    private static IReadOnlyList<ConfigRow> Rows() => [Plain("Db:Host", "h1", "h-dev"), Secret("Api:Key"), Plain("Remote:Only", "r", status: null)];

    private static ConfigLayers Layers(string runtime) => new(
        runtime,
        [
            new ConfigLayer(ConfigLayerKind.AppSettings, "appsettings.json", false),
            new ConfigLayer(ConfigLayerKind.AppSettingsEnvironment, $"appsettings.{runtime}.json", false),
            new ConfigLayer(ConfigLayerKind.UserSecrets, "secrets.json", true),
        ],
        [
            new KeyLayers("Api:Key", [new KeyLayerValue(2, new StateValue.Secret(null, "fp"))], 2, new StateValue.Secret(new Uri("https://kv.vault.azure.net/secrets/api"), "fp"), AzureRelation.Same),
            new KeyLayers("Db:Host", [new KeyLayerValue(0, new StateValue.Plain("h0")), new KeyLayerValue(1, new StateValue.Plain("h-dev"))], 1, new StateValue.Plain("h1"), AzureRelation.Differs),
            new KeyLayers("Logging:LogLevel:Default", [new KeyLayerValue(0, new StateValue.Plain("Information")), new KeyLayerValue(1, new StateValue.Plain("Debug"))], 1, null, AzureRelation.MissingInAzure),
            new KeyLayers("Remote:Only", [], null, new StateValue.Plain("r"), AzureRelation.MissingLocally),
        ]);

    private ProjectSession SeedLayers(string? select = null)
    {
        LayersService.Result = Layers;
        var session = Seed(Rows());
        if (select is not null)
        {
            session.Select(select);
        }

        return session;
    }

    private static List<string> LayerRows<T>(IRenderedComponent<T> cut)
        where T : Microsoft.AspNetCore.Components.IComponent =>
        [.. cut.FindAll(".az-layer").Select(l => l.GetAttribute("data-file")!)];

    private static List<string> Headers<T>(IRenderedComponent<T> cut)
        where T : Microsoft.AspNetCore.Components.IComponent =>
        [.. cut.FindAll(".az-keytree-header [role=columnheader]").Select(h => h.TextContent.Trim())];

    [Fact]
    public void Layers_AreReadForTheDefaultRuntimeAndCachedInTheSession()
    {
        var session = SeedLayers();
        var cut = RenderBrowse(session);

        cut.WaitForAssertion(() => Assert.NotNull(session.Layers));
        Assert.Equal(["Development"], LayersService.Calls);
        Assert.Equal("Development", session.Layers!.RuntimeEnvironment);
    }

    [Fact]
    public void LayersSection_ListsTheSourcesInOrder_MarksTheWinner_AndAddsAzureAsAReference()
    {
        var cut = RenderBrowse(SeedLayers("Db:Host"));

        cut.WaitForAssertion(() => Assert.Equal(["appsettings.json", "appsettings.Development.json", "secrets.json", "azure"], LayerRows(cut)));
        var winner = cut.Find(".az-layer.winner");
        Assert.Equal("appsettings.Development.json", winner.GetAttribute("data-file"));
        Assert.Contains("h-dev", winner.TextContent);
        Assert.Contains("wins", winner.TextContent);
        Assert.Contains("h0", cut.Find(".az-layer[data-file='appsettings.json']").TextContent);
        Assert.Contains("—", cut.Find(".az-layer[data-file='secrets.json']").TextContent);
        var azure = cut.Find(".az-layer.azure");
        Assert.Contains("h1", azure.TextContent);
        Assert.Contains("differs from runtime", azure.TextContent);
        Assert.Contains("dev", azure.TextContent);
    }

    [Fact]
    public void LayersSection_SecretValues_AreMaskedOnly()
    {
        var cut = RenderBrowse(SeedLayers("Api:Key"));

        cut.WaitForAssertion(() => Assert.Contains("wins", cut.Find(".az-layer.winner").TextContent));
        Assert.Equal("secrets.json", cut.Find(".az-layer.winner").GetAttribute("data-file"));
        Assert.Contains(SecretPolicy.Mask, cut.Find(".az-layer.winner").TextContent);
        Assert.Contains("same as runtime", cut.Find(".az-layer.azure").TextContent);
        Assert.DoesNotContain("fp", cut.Find(".az-layers").TextContent);
        Assert.DoesNotContain(Sentinel, cut.Markup);
    }

    [Fact]
    public void LayersSection_KeyOnlyInAzure_SaysNoLocalFileSetsIt()
    {
        var cut = RenderBrowse(SeedLayers("Remote:Only"));

        cut.WaitForAssertion(() => Assert.Contains("not in any local file", cut.Find(".az-layer.azure").TextContent));
        Assert.Empty(cut.FindAll(".az-layer.winner"));
        Assert.Contains("No local file sets this key for Development", cut.Markup);
    }

    [Fact]
    public void RuntimePicker_InTheSectionHeader_ReloadsTheLayersForTheChosenEnvironment()
    {
        var session = SeedLayers("Db:Host");
        var cut = RenderBrowse(session);
        cut.WaitForAssertion(() => Assert.NotNull(session.Layers));

        var picker = cut.Find(".az-inspector-section-header select[aria-label='Runtime environment']");
        Assert.Equal(["Development", "Staging", "Production"], picker.QuerySelectorAll("option").Select(o => o.TextContent));
        picker.Change("Staging");

        cut.WaitForAssertion(() => Assert.Equal("Staging", session.Layers?.RuntimeEnvironment));
        Assert.Equal(["Development", "Staging"], LayersService.Calls);
        Assert.Contains("appsettings.Staging.json", LayerRows(cut));
    }

    [Fact]
    public void LayersSection_ReadFails_ShowsTheReason()
    {
        LayersService.Error = new IOException("appsettings.json is locked");
        var session = Seed(Rows());
        session.Select("Db:Host");
        var cut = RenderBrowse(session);

        cut.WaitForAssertion(() => Assert.Contains("Could not read the config files: appsettings.json is locked", cut.Markup));
    }

    [Fact]
    public void LayerFilter_LimitsRowsToTheFileKeys_AddsKeysOnlyTheFileHas_AndShowsItsColumn()
    {
        var session = SeedLayers();
        session.SetLayerFilter("appsettings.json");
        var cut = RenderBrowse(session);

        cut.WaitForAssertion(() => Assert.NotNull(cut.FindAll("[data-path='Logging:LogLevel:Default']").FirstOrDefault()));
        Assert.Equal("appsettings.json", Headers(cut)[1]);
        Assert.NotEmpty(cut.FindAll("[data-path='Db:Host']"));
        Assert.Empty(cut.FindAll("[data-path='Api:Key']"));
        Assert.Empty(cut.FindAll("[data-path='Remote:Only']"));
        Assert.Contains("Information", cut.Find("[data-path='Logging:LogLevel:Default']").TextContent);
        Assert.Contains("h0", cut.Find("[data-path='Db:Host']").TextContent);
        Assert.Contains("appsettings.json", cut.Find(".az-browse-chip").TextContent);
    }

    [Fact]
    public void LayerFilter_Chip_ClearsTheFilter()
    {
        var session = SeedLayers();
        session.SetLayerFilter("appsettings.json");
        var cut = RenderBrowse(session);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-path='Logging:LogLevel:Default']")));

        cut.Find("button[aria-label='Clear file filter']").Click();

        Assert.Null(session.LayerFilter);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-path='Remote:Only']")));
        Assert.Empty(cut.FindAll("[data-path='Logging:LogLevel:Default']"));
    }

    [Fact]
    public void LayerFilter_KeyOnlyInTheFile_CanBeSelectedAndShowsItsLayers()
    {
        var session = SeedLayers("Logging:LogLevel:Default");
        session.SetLayerFilter("appsettings.json");
        var cut = RenderBrowse(session);

        cut.WaitForAssertion(() => Assert.Contains("Debug", cut.Find(".az-layer.winner").TextContent));
        Assert.Contains("not in Azure", cut.Find(".az-layer.azure").TextContent);
    }

    [Fact]
    public void RuntimeChangedWhileReading_OlderResultIsDropped_NoExtraRead()
    {
        var first = new TaskCompletionSource<ConfigLayers>();
        LayersService.Gates.Enqueue(first);
        var session = SeedLayers("Db:Host");
        var cut = RenderBrowse(session);
        cut.WaitForAssertion(() => Assert.Equal(["Development"], LayersService.Calls));

        cut.InvokeAsync(() => session.SetRuntimeEnvironment("Staging"));
        cut.WaitForAssertion(() => Assert.Equal("Staging", session.Layers?.RuntimeEnvironment));
        cut.InvokeAsync(() => first.SetResult(Layers("Development")));

        cut.WaitForAssertion(() => Assert.Equal("Staging", session.Layers?.RuntimeEnvironment));
        Assert.Equal(["Development", "Staging"], LayersService.Calls);
    }

    [Fact]
    public void InvalidatedWhileReading_StaleResultIsDropped_AndTheLayersAreReadAgain()
    {
        var first = new TaskCompletionSource<ConfigLayers>();
        LayersService.Gates.Enqueue(first);
        var session = SeedLayers("Db:Host");
        var cut = RenderBrowse(session);
        cut.WaitForAssertion(() => Assert.Equal(["Development"], LayersService.Calls));

        cut.InvokeAsync(() => session.Invalidate(InvalidationCause.Refresh));
        cut.WaitForAssertion(() => Assert.Equal(2, LayersService.Calls.Count));
        var fresh = session.Layers;
        cut.InvokeAsync(() => first.SetResult(new ConfigLayers("Development", [], [])));

        cut.WaitForAssertion(() => Assert.NotNull(session.Layers));
        Assert.NotEmpty(session.Layers!.Layers);
        Assert.Same(fresh ?? session.Layers, session.Layers);
        Assert.Equal(2, LayersService.Calls.Count);
    }

    [Fact]
    public void FileOnlyKey_DeleteIsDisabled_InTheInspectorAndTheCommand()
    {
        var session = SeedLayers("Logging:LogLevel:Default");
        session.SetLayerFilter("appsettings.json");
        var cut = RenderBrowse(session);
        cut.WaitForAssertion(() => Assert.Contains("Debug", cut.Find(".az-layer.winner").TextContent));

        var delete = cut.FindAll(".az-inspector fluent-button").Single(b => b.TextContent.Trim() == "Delete");
        Assert.True(delete.HasAttribute("disabled"));
        var command = Services.GetRequiredService<ProjectCommandTargets>().Find(ProjectId, CommandIds.BrowseDelete)!;
        Assert.False(command.IsEnabled!());
    }
}
