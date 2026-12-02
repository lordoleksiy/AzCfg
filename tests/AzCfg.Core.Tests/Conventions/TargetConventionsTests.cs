using AzCfg.Core.Conventions;
using AzCfg.Core.Model;

namespace AzCfg.Core.Tests.Conventions;

/// <summary>ADR 0017 D7: hard-coded target recommendations per project kind.</summary>
public class TargetConventionsTests
{
    private const string Csproj = "src/Orders/Orders.csproj";

    [Fact]
    public void Functions_RecommendsLocalSettingsForValuesAndSecrets()
    {
        var project = new ProjectInfo("repo", Csproj, "Orders", IsAzureFunctions: true, UserSecretsId: null);

        var recommendation = TargetConventions.Recommend(project);

        Assert.NotNull(recommendation);
        Assert.Equal(new LocalTargetBinding(LocalTargetKind.LocalSettings, Csproj, LocalFileFormat.FlatDictionary), recommendation.Values);
        Assert.Equal(recommendation.Values, recommendation.Secrets);
        Assert.False(string.IsNullOrWhiteSpace(recommendation.Reason));
    }

    [Theory]
    [InlineData(ProjectKind.Web)]
    [InlineData(ProjectKind.Worker)]
    public void WebOrWorker_RecommendsAppSettingsLocalAndUserSecrets(ProjectKind kind)
    {
        var project = new ProjectInfo("repo", Csproj, "Orders", false, null) { Kind = kind };

        var recommendation = TargetConventions.Recommend(project);

        Assert.NotNull(recommendation);
        Assert.Equal(new LocalTargetBinding(LocalTargetKind.AppSettingsLocal, Csproj, LocalFileFormat.NestedJson), recommendation.Values);
        Assert.Equal(new LocalTargetBinding(LocalTargetKind.UserSecrets, Csproj, LocalFileFormat.NestedJson), recommendation.Secrets);
    }

    [Fact]
    public void Library_HasNoRecommendation()
    {
        Assert.Null(TargetConventions.Recommend(new ProjectInfo("repo", Csproj, "Orders", false, null, IsLibrary: true)));
    }

    [Theory]
    [InlineData(true, false, ProjectKind.Functions)]
    [InlineData(false, true, ProjectKind.Library)]
    [InlineData(false, false, ProjectKind.Worker)]
    public void ProjectInfoKind_DefaultsFromFlags(bool functions, bool library, ProjectKind expected)
    {
        Assert.Equal(expected, new ProjectInfo("repo", Csproj, "Orders", functions, null, library).Kind);
    }
}
