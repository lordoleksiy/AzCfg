using AzCfg.Core.Duplicates;
using AzCfg.Core.Model;
using AzCfg.Ui.Application.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AzCfg.Ui.Tests.Application.Configuration;

/// <summary>ADR 0020 D3 over real temp files (appsettings*.json are patchable; the in-memory user-secrets are not).</summary>
public sealed class DuplicateServiceTests
{
    private const string Tracked = "{\n  // keep me\n  \"Db\": { \"Host\": \"tracked\", \"Port\": 1 }\n}\n";
    private const string Local = "{\n  \"Db\": { \"Host\": \"local\" },\n  \"Only\": \"x\"\n}\n";

    private static string PathOf(ConfigurationWorld world, string name) => Path.Combine(Path.GetDirectoryName(world.CsprojPath)!, name);

    private static IDuplicateService Service(ConfigurationWorld world) => world.Provider.GetRequiredService<IDuplicateService>();

    private static LocalTargetBinding Target(ConfigurationWorld world, LocalTargetKind kind, string? name = null) =>
        new(kind, world.CsprojPath, LocalFileFormat.NestedJson, name);

    private static ConfigurationWorld Seeded(string? development = null)
    {
        var world = new ConfigurationWorld();
        File.WriteAllText(PathOf(world, "appsettings.json"), Tracked);
        File.WriteAllText(PathOf(world, "appsettings.local.json"), Local);
        if (development is not null)
        {
            File.WriteAllText(PathOf(world, "appsettings.Development.json"), development);
        }

        return world;
    }

    [Fact]
    public async Task FindAsync_IncludedFileAndValuesTarget_AreOneLayer_EnvironmentOverrideIsNot()
    {
        using var world = Seeded("{ \"Db\": { \"Host\": \"dev\" } }");

        var found = await Service(world).FindAsync(world.Binding, default);

        var copies = Assert.Single(found);
        Assert.Equal("Db:Host", copies.Key);
        Assert.Equal(["appsettings.local.json", "appsettings.json"], copies.Copies.Select(c => c.Target.ResolvedFileName));
    }

    [Fact]
    public async Task FindAsync_ExcludedFile_IsNotRead()
    {
        using var world = Seeded();
        var binding = await world.Provider.GetRequiredService<IProjectFileSetService>().SetIncludedAsync(world.Binding, "appsettings.json", false, default);

        Assert.Empty(await Service(world).FindAsync(binding, default));
    }

    [Fact]
    public async Task FindAsync_KeyInSecretsTarget_IsASecretCopy()
    {
        using var world = Seeded();
        await world.WriteSecretsAsync(new LocalValue("Only", "SECRET"));

        var copies = Assert.Single(await Service(world).FindAsync(world.Binding, default), c => c.Key == "Only");

        Assert.True(copies.Copies.Single(c => c.Target.Kind == LocalTargetKind.UserSecrets).IsSecret);
        Assert.DoesNotContain("SECRET", copies.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResolveAsync_KeepThisCopy_RemovesTheKeyElsewhereAndLeavesTheRestByteIdentical()
    {
        using var world = Seeded();
        var local = Target(world, LocalTargetKind.AppSettingsLocal);

        await Service(world).ResolveAsync(world.Binding, new("Db:Host", local, local), default);

        Assert.Equal(Local, File.ReadAllText(PathOf(world, "appsettings.local.json")));
        var tracked = File.ReadAllText(PathOf(world, "appsettings.json"));
        Assert.DoesNotContain("tracked", tracked, StringComparison.Ordinal);
        Assert.Contains("// keep me", tracked, StringComparison.Ordinal);
        Assert.Contains("\"Port\": 1", tracked, StringComparison.Ordinal);
        Assert.Empty(await Service(world).FindAsync(world.Binding, default));
    }

    [Fact]
    public async Task ResolveAsync_MoveToTrackedFile_SetsTheSourceValueThere()
    {
        using var world = Seeded();
        var local = Target(world, LocalTargetKind.AppSettingsLocal);
        var tracked = Target(world, LocalTargetKind.AppSettings);

        await Service(world).ResolveAsync(world.Binding, new("Db:Host", local, tracked), default);

        Assert.Contains("\"Host\": \"local\"", File.ReadAllText(PathOf(world, "appsettings.json")), StringComparison.Ordinal);
        Assert.DoesNotContain("Host", File.ReadAllText(PathOf(world, "appsettings.local.json")), StringComparison.Ordinal);
        Assert.Empty(await Service(world).FindAsync(world.Binding, default));
    }

    [Fact]
    public async Task ResolveAsync_SecretIntoTrackedFile_ThrowsAndWritesNothing()
    {
        using var world = Seeded();
        await world.WriteSecretsAsync(new LocalValue("Db:Host", "SECRET"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(world).ResolveAsync(
            world.Binding, new("Db:Host", world.Secrets, Target(world, LocalTargetKind.AppSettings)), default));

        Assert.Equal(Tracked, File.ReadAllText(PathOf(world, "appsettings.json")));
        Assert.Equal(Local, File.ReadAllText(PathOf(world, "appsettings.local.json")));
    }

    [Fact]
    public async Task ResolveAsync_FileChangedSinceItWasRead_IsRefusedBeforeTheFirstWrite()
    {
        using var world = Seeded();
        await Service(world).FindAsync(world.Binding, default);
        File.WriteAllText(PathOf(world, "appsettings.local.json"), Local + "\n");
        var local = Target(world, LocalTargetKind.AppSettingsLocal);
        var tracked = Target(world, LocalTargetKind.AppSettings);

        var error = await Assert.ThrowsAsync<LocalFileChangedException>(() => Service(world).ResolveAsync(world.Binding, new("Db:Host", local, tracked), default));

        Assert.Equal("appsettings.local.json", error.FileName);
        Assert.Equal(Tracked, File.ReadAllText(PathOf(world, "appsettings.json")));
    }

    [Fact]
    public async Task ResolveAsync_AFileThatCannotBePatched_AbortsBeforeTheFirstWrite()
    {
        using var world = Seeded();
        await world.WriteSecretsAsync(new LocalValue("Db:Host", "SECRET"));
        var local = Target(world, LocalTargetKind.AppSettingsLocal);

        // The in-memory user-secrets target is not patchable: keeping the local copy would have to edit it.
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(world).ResolveAsync(world.Binding, new("Db:Host", local, local), default));

        Assert.Equal(Tracked, File.ReadAllText(PathOf(world, "appsettings.json")));
        Assert.Equal(Local, File.ReadAllText(PathOf(world, "appsettings.local.json")));
    }

    [Fact]
    public async Task ResolveAsync_KeyThatIsNotDuplicated_Throws()
    {
        using var world = Seeded();
        var local = Target(world, LocalTargetKind.AppSettingsLocal);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(world).ResolveAsync(world.Binding, new("Only", local, local), default));
    }
}
