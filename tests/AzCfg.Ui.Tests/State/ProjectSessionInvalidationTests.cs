using AzCfg.Core.Layers;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Configuration;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Application.Sync;
using static AzCfg.Ui.Tests.Features.Browse.BrowseFixtures;

namespace AzCfg.Ui.Tests.State;

/// <summary>ADR 0019 D4: one cache per sub-model, <c>Invalidate(cause)</c>, a late result never restores stale data, drafts survive.</summary>
public sealed class ProjectSessionInvalidationTests
{
    private static readonly SyncSummary Summary = new("dev", true, 1, 0, [], [], [], 0);

    private static ConfigurationView View() => new(Binding(), Dev, false, [], [], DateTimeOffset.UnixEpoch)
    {
        Snapshot = new(new RemoteConfig(Dev, [], []), null, Summary),
    };

    private static ComparisonView Comparison() =>
        new(Binding(), new CompareSide.Local(), new CompareSide.Environment(Dev), [], 0, "{}", "{}", DateTimeOffset.UnixEpoch);

    private static ConfigLayers Layers() => new("Development", [], []);

    private static ProjectSession Loaded()
    {
        var session = new ProjectSession("p");
        session.SetEnvironment("dev");
        session.SetView(View());
        session.SetComparison(new CompareSide.Local(), new CompareSide.Environment(Dev), Comparison());
        session.SetLayers(Layers());
        return session;
    }

    [Fact]
    public void SetView_KeepsTheRemoteSnapshotAndSummaryOfTheView()
    {
        var session = Loaded();

        Assert.NotNull(session.Remote);
        Assert.Same(Summary, session.Summary);
    }

    [Fact]
    public void LocalWrite_DropsViewComparisonAndLayers_ReusesTheRemote()
    {
        var session = Loaded();

        session.Invalidate(InvalidationCause.LocalWrite);

        Assert.Null(session.View);
        Assert.Null(session.Comparison);
        Assert.Null(session.Layers);
        Assert.NotNull(session.Remote);
        Assert.NotNull(session.Summary);
    }

    [Fact]
    public void RemoteWrite_DropsEverythingButLayers()
    {
        var session = Loaded();

        session.Invalidate(InvalidationCause.RemoteWrite);

        Assert.Null(session.View);
        Assert.Null(session.Comparison);
        Assert.Null(session.Remote);
        Assert.Null(session.Summary);
        Assert.NotNull(session.Layers);
    }

    [Theory]
    [InlineData(InvalidationCause.Binding)]
    [InlineData(InvalidationCause.Refresh)]
    public void BindingAndRefresh_DropEverything(InvalidationCause cause)
    {
        var session = Loaded();

        session.Invalidate(cause);

        Assert.Null(session.View);
        Assert.Null(session.Comparison);
        Assert.Null(session.Remote);
        Assert.Null(session.Summary);
        Assert.Null(session.Layers);
    }

    [Theory]
    [InlineData(InvalidationCause.LocalWrite)]
    [InlineData(InvalidationCause.RemoteWrite)]
    [InlineData(InvalidationCause.Binding)]
    [InlineData(InvalidationCause.Refresh)]
    public void EveryCause_KeepsTheDrafts_AndClearsTheExternalChangeMessage(InvalidationCause cause)
    {
        var session = Loaded();
        session.SetDraft("dev", new RemoteDraft(Binding(), Dev, "{}", "{}", new Dictionary<DraftKey, DraftSecret>()), 2);
        session.SetExternalChange("appsettings.local.json was changed outside azcfg.");

        session.Invalidate(cause);

        Assert.NotNull(session.DraftFor("dev"));
        Assert.Equal(2, session.PendingCount("dev"));
        Assert.Null(session.ExternalChange);
    }

    [Theory]
    [InlineData(InvalidationCause.LocalWrite)]
    [InlineData(InvalidationCause.RemoteWrite)]
    [InlineData(InvalidationCause.Binding)]
    [InlineData(InvalidationCause.Refresh)]
    public void ALateViewOrComparisonResult_AfterInvalidate_NeverRestoresStaleData(InvalidationCause cause)
    {
        var session = new ProjectSession("p");
        var viewVersion = session.ViewVersion;
        var comparisonVersion = session.ComparisonVersion;

        session.Invalidate(cause);

        Assert.False(session.TrySetView(View(), viewVersion));
        Assert.False(session.TrySetComparison(new CompareSide.Local(), new CompareSide.Environment(Dev), Comparison(), comparisonVersion));
        Assert.Null(session.View);
        Assert.Null(session.Remote);
        Assert.Null(session.Comparison);
    }

    [Fact]
    public void ALateLayersResult_AfterInvalidate_IsDropped_ButNotAfterARemoteWrite()
    {
        var session = new ProjectSession("p");
        var version = session.LayersVersion;
        session.Invalidate(InvalidationCause.RemoteWrite);
        Assert.True(session.TrySetLayers(Layers(), version));

        session.Invalidate(InvalidationCause.LocalWrite);

        Assert.False(session.TrySetLayers(Layers(), version));
        Assert.Null(session.Layers);
    }

    [Fact]
    public void ACurrentResult_IsStored()
    {
        var session = new ProjectSession("p");

        Assert.True(session.TrySetView(View(), session.ViewVersion));
        Assert.NotNull(session.View);
        Assert.NotNull(session.Remote);
    }

    [Fact]
    public void SetEnvironment_Different_DropsTheRemoteAndInvalidatesInFlightViews()
    {
        var session = Loaded();
        var version = session.ViewVersion;

        session.SetEnvironment("prod");

        Assert.Null(session.Remote);
        Assert.False(session.TrySetView(View(), version));
    }
}
