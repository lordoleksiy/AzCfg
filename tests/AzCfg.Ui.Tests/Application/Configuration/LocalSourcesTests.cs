using AzCfg.Core.Model;
using AzCfg.Ui.Application.Configuration;

namespace AzCfg.Ui.Tests.Application.Configuration;

public sealed class LocalSourcesTests
{
    [Theory]
    [InlineData(LocalTargetKind.UserSecrets, "user-secrets")]
    [InlineData(LocalTargetKind.AppSettingsLocal, "appsettings.local.json")]
    [InlineData(LocalTargetKind.LocalSettings, "local.settings.json")]
    public void Of_Kind_FileName(LocalTargetKind kind, string expected) =>
        Assert.Equal(expected, LocalSources.Of(kind));

    [Fact]
    public void Matches_NullFilter_AlwaysTrue() =>
        Assert.True(LocalSources.Matches(null, null));

    [Fact]
    public void Matches_FilterAndCellOfSameSource_True()
    {
        var cell = new LocalCell("v", false, new LocalTargetBinding(LocalTargetKind.UserSecrets, "C:/p/p.csproj", LocalFileFormat.NestedJson), ConfigScope.Service);

        Assert.True(LocalSources.Matches(cell, "USER-SECRETS"));
        Assert.False(LocalSources.Matches(cell, "appsettings.local.json"));
        Assert.False(LocalSources.Matches(null, "user-secrets"));
    }
}
