using AzCfg.Core.Model;
using AzCfg.Ui.Application.State;

namespace AzCfg.Ui.Tests.State;

/// <summary>ADR 0021 D1: Browse presentation Tree | File | JSON; the File lens file survives invalidation.</summary>
public sealed class ProjectSessionLensTests
{
    private static readonly LocalTargetBinding File = new(LocalTargetKind.AppSettingsLocal, "/repo/Api/Api.csproj", LocalFileFormat.NestedJson);

    [Fact]
    public void SetLensFile_ShowsFile_JsonOff()
    {
        var session = new ProjectSession("p");
        session.SetJsonView(true);

        session.SetLensFile(File);

        Assert.Equal(File, session.LensFile);
        Assert.False(session.JsonView);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SetJsonView_EitherWay_LeavesTheFileLens(bool json)
    {
        var session = new ProjectSession("p");
        session.SetLensFile(File);

        session.SetJsonView(json);

        Assert.Null(session.LensFile);
    }

    [Fact]
    public void LensFile_SurvivesInvalidate()
    {
        var session = new ProjectSession("p");
        session.SetLensFile(File);

        session.Invalidate(InvalidationCause.Refresh);

        Assert.Equal(File, session.LensFile);
    }
}
