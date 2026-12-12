using AzCfg.Ui.Application.Workspace;
using Microsoft.Extensions.Time.Testing;

namespace AzCfg.Ui.Tests.Application.Workspace;

/// <summary>1.4.1: the last project selected in a folder is per-user state of that folder's entry.</summary>
public sealed class WorkspaceRegistryLastProjectTests : IDisposable
{
    private readonly string _state = Path.Combine(Path.GetTempPath(), $"azcfg-reg-{Guid.NewGuid():N}");
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-01-01T00:00:00Z"));

    private WorkspaceRegistry Registry() => new(_state, _time);

    public void Dispose()
    {
        if (Directory.Exists(_state))
        {
            Directory.Delete(_state, true);
        }
    }

    [Fact]
    public async Task SetLastProjectAsync_IsKept_WhenTheFolderIsOpenedAgain()
    {
        var root = Path.Combine(_state, "repos", "Shop");
        var csproj = Path.Combine(root, "src", "Api", "Api.csproj");
        await Registry().AddOrTouchAsync(root, default);

        await Registry().SetLastProjectAsync(root, csproj, default);
        _time.Advance(TimeSpan.FromDays(1));
        await Registry().AddOrTouchAsync(root, default);

        Assert.Equal(csproj, Assert.Single(await Registry().ListAsync(default)).LastProject);
    }

    [Fact]
    public async Task SetLastProjectAsync_UnknownFolder_AddsNothing()
    {
        await Registry().SetLastProjectAsync(Path.Combine(_state, "nowhere"), "x.csproj", default);

        Assert.Empty(await Registry().ListAsync(default));
    }
}
