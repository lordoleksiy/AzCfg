using AzCfg.Core.Health;
using AzCfg.Core.Remotes;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Environments;
using AzCfg.Ui.Application.Health;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Application.Workspace;
using AzCfg.Ui.Features.Problems;
using AzCfg.Ui.Tests.Features.Sync;
using Bunit;

namespace AzCfg.Ui.Tests.Features.Problems;

/// <summary>ADR 0014 amendment 3 rule 6: MigrationCandidate → "Review migration", RemoteDrift → "Compare".</summary>
public sealed class ProblemsMigrationTests : ProblemsContext
{
    private static ProblemRow Finding(HealthCheckKind kind, string? key = null) =>
        new(HealthSeverity.Info, kind, "finding", "dev", key, null) { Remote = "func" };

    private void SeedRemoteProject()
    {
        var binding = SyncFixtures.Binding() with
        {
            Remotes = [new RemoteBinding("func", RemoteKind.AppServiceSettings, new Dictionary<string, RemoteLocation> { ["dev"] = new(RemoteKind.AppServiceSettings, "func-app") })],
        };
        Workspace.SetTree(new WorkspaceTree("C:/src", [], [SyncFixtures.Node(binding)]));
        Workspace.SetEnvironments(new EnvironmentsSnapshot(null, [SyncFixtures.Dev, SyncFixtures.Prod]));
    }

    [Fact]
    public void PrimaryOf_MigrationKinds()
    {
        Assert.Equal(ProblemAction.ReviewMigration, ProblemActions.PrimaryOf(Finding(HealthCheckKind.MigrationCandidate)));
        Assert.Equal(ProblemAction.Compare, ProblemActions.PrimaryOf(Finding(HealthCheckKind.RemoteDrift, "Mode")));
    }

    [Fact]
    public void Click_ReviewMigration_OpensSyncMigrateOfTheProject()
    {
        SeedRemoteProject();
        Problems.Rows.Add(Finding(HealthCheckKind.MigrationCandidate));
        var cut = Render<ProblemsSection>();

        Click(cut, "Review migration");

        cut.WaitForAssertion(() => Assert.True(Sessions.TryGet(SyncFixtures.ProjectId, out _)));
        Sessions.TryGet(SyncFixtures.ProjectId, out var session);
        Assert.Equal(ProjectMode.Sync, session!.Mode);
        Assert.Equal(SyncView.Migrate, session.SyncView);
        Assert.Equal("dev", session.EnvironmentName);
    }

    [Fact]
    public void Click_Compare_SetsTheSidesKeyAndMode()
    {
        SeedRemoteProject();
        Problems.Rows.Add(Finding(HealthCheckKind.RemoteDrift, "Mode"));
        var cut = Render<ProblemsSection>();

        Click(cut, "Compare");

        cut.WaitForAssertion(() => Assert.True(Sessions.TryGet(SyncFixtures.ProjectId, out _)));
        Sessions.TryGet(SyncFixtures.ProjectId, out var session);
        Assert.Equal(ProjectMode.Compare, session!.Mode);
        Assert.Equal("Mode", session.SelectedKey);
        Assert.Equal("func", Assert.IsType<CompareSide.Environment>(session.CompareLeft).Env.Remote!.Name);
        Assert.Null(Assert.IsType<CompareSide.Environment>(session.CompareRight).Env.Remote);
    }
}
