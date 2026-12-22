using AzCfg.Core.Map;
using AzCfg.Ui.Application.Map;

namespace AzCfg.Ui.Tests.Application.Map;

public sealed class MapProjectionTests
{
    private static MapViewState State(MapFilters? filters = null, params string[] selected)
    {
        var state = new MapViewState();
        foreach (var name in selected)
        {
            state.ToggleService(name);
        }

        state.SetFilters(filters ?? new MapFilters());
        return state;
    }

    private static string[] Keys(MapListing listing) => [.. listing.Items.OfType<MapRowItem>().Select(r => r.Row.Key)];

    [Fact]
    public void Build_AllSelected_GroupsStartCollapsed()
    {
        var listing = MapProjection.Build(MapFixtures.Sample(), State());
        Assert.Equal(["global", "orders", "billing"], listing.Items.OfType<MapGroupItem>().Select(g => g.Service.Name));
        Assert.All(listing.Items, i => Assert.IsType<MapGroupItem>(i));
        Assert.All(listing.Items.OfType<MapGroupItem>(), g => Assert.False(g.Expanded));
    }

    [Fact]
    public void Build_GroupHeader_CountsMissingAndDifferentKeysOfTheService()
    {
        var orders = MapProjection.Build(MapFixtures.Sample(), State()).Items.OfType<MapGroupItem>().Single(g => g.Service.Name == "orders");
        Assert.Equal(1, orders.MissingCount);
        Assert.Equal(1, orders.DifferenceCount);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    public void Expanded_ByNumberOfChosenServices(int chosen, bool expanded)
    {
        var state = new MapViewState();
        foreach (var name in new[] { "a", "b", "c", "d" }.Take(chosen))
        {
            state.ToggleService(name);
        }

        Assert.Equal(expanded, state.IsExpanded("a"));
    }

    [Fact]
    public void Build_OneServiceChosen_ShowsOnlyItAndItsRows()
    {
        var listing = MapProjection.Build(MapFixtures.Sample(), State(null, "orders"));
        Assert.Equal(["orders"], listing.Items.OfType<MapGroupItem>().Select(g => g.Service.Name));
        Assert.Equal(["Db:Host", "Db:Port", "Feature:New", "Db:Password", "Skip:Me"], Keys(listing));
    }

    [Fact]
    public void ToggleExpanded_FlipsTheDefault_AndChangingTheSelectionForgetsIt()
    {
        var state = State(null, "orders");
        state.ToggleExpanded("orders");
        Assert.False(state.IsExpanded("orders"));
        state.ToggleService("billing");
        Assert.True(state.IsExpanded("orders"));
        state.SelectAll();
        Assert.True(state.AllSelected);
        Assert.False(state.IsExpanded("orders"));
    }

    [Fact]
    public void ToggleService_SelectingTheSameTwice_ReturnsToAll()
    {
        var state = State(null, "orders");
        state.ToggleService("orders");
        Assert.True(state.AllSelected);
    }

    [Fact]
    public void Filters_DifferencesOnly_KeepsRowsWithADifference_AndDropsEmptyGroups()
    {
        var listing = MapProjection.Build(MapFixtures.Sample(), State(new MapFilters(Differences: true), "orders", "global", "billing"));
        Assert.Equal(["global", "orders"], listing.Items.OfType<MapGroupItem>().Select(g => g.Service.Name));
        Assert.Equal(["Log:Level", "Db:Port"], Keys(listing));
        Assert.Equal(2, listing.MatchedRows);
    }

    [Fact]
    public void Filters_DifferencesAndMissing_ShowRowsMatchingEither()
    {
        var listing = MapProjection.Build(MapFixtures.Sample(), State(new MapFilters(Differences: true, Missing: true), "orders"));
        Assert.Equal(["Db:Port", "Feature:New"], Keys(listing));
    }

    [Fact]
    public void Filters_IgnoredRows_NeverMatchDifferencesOrMissing()
    {
        var listing = MapProjection.Build(MapFixtures.Sample(), State(new MapFilters(Missing: true), "orders"));
        Assert.DoesNotContain("Skip:Me", Keys(listing));
    }

    [Fact]
    public void Filters_Secrets_KeepsRowsWithASecretCell()
    {
        var listing = MapProjection.Build(MapFixtures.Sample(), State(new MapFilters(Secrets: true), "orders"));
        Assert.Equal(["Db:Password"], Keys(listing));
    }

    [Fact]
    public void Filters_Combined_AreAnded()
    {
        var listing = MapProjection.Build(MapFixtures.Sample(), State(new MapFilters(Missing: true, Secrets: true), "orders"));
        Assert.Empty(listing.Items);
    }

    [Fact]
    public void Filters_Text_MatchesKeyIgnoringCase()
    {
        var listing = MapProjection.Build(MapFixtures.Sample(), State(new MapFilters(Text: "db:p"), "orders"));
        Assert.Equal(["Db:Port", "Db:Password"], Keys(listing));
    }

    [Fact]
    public void Filters_Text_MatchesServiceNameAndKeepsAllItsRows()
    {
        var listing = MapProjection.Build(MapFixtures.Sample(), State(new MapFilters(Text: "BILL"), "orders", "billing"));
        Assert.Equal(["billing"], listing.Items.OfType<MapGroupItem>().Select(g => g.Service.Name));
        Assert.Equal(["Url"], Keys(listing));
    }

    [Fact]
    public void Filters_NoMatch_GivesAnEmptyListing()
    {
        var listing = MapProjection.Build(MapFixtures.Sample(), State(new MapFilters(Text: "zzz")));
        Assert.Empty(listing.Items);
        Assert.Equal(0, listing.GroupCount);
    }

    [Fact]
    public void ServiceNames_AreNarrowedByTheQuery()
    {
        var map = MapFixtures.Sample();
        Assert.Equal(["global", "orders", "billing"], MapProjection.ServiceNames(map, null));
        Assert.Equal(["orders"], MapProjection.ServiceNames(map, " ORD "));
    }

    [Fact]
    public void Build_HundredServicesFiftyKeys_ListsEveryHeaderAndStaysCheap()
    {
        var services = Enumerable.Range(0, 100).Select(s => MapFixtures.Service($"svc{s:000}", null,
            [.. Enumerable.Range(0, 50).Select(k => MapFixtures.Row($"K:{k:00}", null, MapFixtures.Plain("a"), MapFixtures.Plain("b", MapRelation.Different)))])).ToArray();
        var map = MapFixtures.Map(services);
        Assert.Equal(100, MapProjection.Build(map, new MapViewState()).Items.Count);
        var state = new MapViewState();
        state.SetFilters(new MapFilters(Differences: true));
        Assert.Equal(5000, MapProjection.Build(map, state).MatchedRows);
    }
}
