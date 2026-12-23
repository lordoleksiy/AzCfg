using AzCfg.Ui.Application.Launch;

namespace AzCfg.Ui.Tests.Application.Launch;

/// <summary>ADR 0024 D7: <c>azcfg ui --review FILE</c> accepts a full local path only.</summary>
public sealed class LaunchTargetsReviewTests
{
    private static readonly string Plan = Path.Combine(Path.GetTempPath(), "plans", "..", "orders.plan.json");

    [Fact]
    public void ReviewPath_AFullLocalPath_IsNormalised()
    {
        Assert.Equal(Path.Combine(Path.GetFullPath(Path.GetTempPath()), "orders.plan.json"), LaunchTargets.ReviewPath(Plan));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("plan.json")]
    [InlineData("./plan.json")]
    [InlineData("../plan.json")]
    [InlineData(@"\\server\share\plan.json")]
    [InlineData("//server/share/plan.json")]
    [InlineData(@"\\?\C:\plans\plan.json")]
    [InlineData(@"\plan.json")]
    public void ReviewPath_NotAFullLocalPath_IsNull(string? path) => Assert.Null(LaunchTargets.ReviewPath(path));

    [Fact]
    public void Resolve_WithAPlan_KeepsTheFolderAndAddsThePlan()
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));

        var request = LaunchTargets.Resolve(folder, isDefault: false, review: Plan);

        Assert.Equal(new LaunchRequest(folder, Review: LaunchTargets.ReviewPath(Plan)), request);
    }

    [Fact]
    public void Resolve_OnlyAPlan_OpensNoFolder() =>
        Assert.Equal(new LaunchRequest(null, Review: LaunchTargets.ReviewPath(Plan)), LaunchTargets.Resolve(null, isDefault: true, review: Plan));

    [Fact]
    public void Resolve_WithoutAPlan_IsAsBefore()
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));

        Assert.Equal(LaunchTargets.Resolve(folder, false), LaunchTargets.Resolve(folder, false, null));
    }
}
