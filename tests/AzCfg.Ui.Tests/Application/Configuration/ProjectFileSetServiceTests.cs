using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Ui.Application.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AzCfg.Ui.Tests.Application.Configuration;

/// <summary>ADR 0020 D2: the file set of the project folder and its per-user overrides in the binding.</summary>
public sealed class ProjectFileSetServiceTests
{
    private static string Dir(ConfigurationWorld world) => Path.GetDirectoryName(world.CsprojPath)!;

    private static void Seed(ConfigurationWorld world, params string[] names)
    {
        foreach (var name in names)
        {
            File.WriteAllText(Path.Combine(Dir(world), name), "{ }");
        }
    }

    private static IProjectFileSetService Service(ConfigurationWorld world) => world.Provider.GetRequiredService<IProjectFileSetService>();

    private static string[] Names(ProjectFileSet set, ProjectFileRole role) =>
        [.. set.Files.Where(f => f.Role == role).Select(f => f.Target.ResolvedFileName)];

    [Fact]
    public async Task GetAsync_DefaultsToBoundFilesAndEveryExistingAppSettingsIncluded()
    {
        using var world = new ConfigurationWorld();
        Seed(world, "appsettings.json", "appsettings.Development.json", "appsettings.local.json");

        var set = await Service(world).GetAsync(world.Binding, default);

        Assert.True(set.IsDefault);
        Assert.Equal(["appsettings.local.json"], Names(set, ProjectFileRole.ValuesTarget));
        Assert.Equal(["secrets.json"], Names(set, ProjectFileRole.SecretsTarget));
        Assert.Equal(["appsettings.json", "appsettings.Development.json"], Names(set, ProjectFileRole.Included));
        Assert.True(set.Files.Single(f => f.Role == ProjectFileRole.ValuesTarget).Exists);
    }

    [Fact]
    public async Task SetIncludedAsync_ExcludesAFile_SavesTheBinding_AndResetClearsIt()
    {
        using var world = new ConfigurationWorld();
        Seed(world, "appsettings.json", "appsettings.Development.json");
        var state = world.Provider.GetRequiredService<IUserStateStore>();

        var updated = await Service(world).SetIncludedAsync(world.Binding, "appsettings.Development.json", false, default);

        Assert.Equal([new ProjectFileChoice("appsettings.Development.json", false)], updated.FileSet);
        Assert.Equal(updated.FileSet, (await state.LoadBindingAsync(world.Binding.RepoPath, default))!.FileSet);
        var set = await Service(world).GetAsync(updated, default);
        Assert.False(set.IsDefault);
        Assert.Equal(["appsettings.Development.json"], Names(set, ProjectFileRole.Excluded));

        var back = await Service(world).SetIncludedAsync(updated, "appsettings.Development.json", true, default);
        Assert.Equal([new ProjectFileChoice("appsettings.Development.json", true)], back.FileSet);
        Assert.Equal(["appsettings.Development.json"], Names(await Service(world).GetAsync(back, default), ProjectFileRole.Included).Intersect(["appsettings.Development.json"]));

        var reset = await Service(world).ResetAsync(updated, default);
        Assert.Null(reset.FileSet);
        Assert.Null((await state.LoadBindingAsync(world.Binding.RepoPath, default))!.FileSet);
    }

    [Fact]
    public async Task SetIncludedAsync_BoundTargetOrUnknownFile_Throws()
    {
        using var world = new ConfigurationWorld();
        Seed(world, "appsettings.local.json");

        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(world).SetIncludedAsync(world.Binding, "appsettings.local.json", false, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(world).SetIncludedAsync(world.Binding, "appsettings.Nope.json", false, default));
    }
}
