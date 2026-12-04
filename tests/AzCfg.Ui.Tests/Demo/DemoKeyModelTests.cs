using AzCfg.Core.Abstractions;
using AzCfg.Core.Duplicates;
using AzCfg.Core.Model;
using AzCfg.Ui.Application.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AzCfg.Ui.Tests.Demo;

/// <summary>ADR 0020 in <c>--demo</c>: the demo services win over the real ones, and the sample has a duplicate and a file set to show.</summary>
public sealed class DemoKeyModelTests
{
    [Fact]
    public async Task Demo_RegistersTheDemoDuplicateAndFileSetServices()
    {
        await using var app = await DemoApp.StartAsync("--demo");

        Assert.IsType<AzCfg.Ui.Demo.DemoDuplicateService>(app.Services.GetRequiredService<IDuplicateService>());
        Assert.IsType<AzCfg.Ui.Demo.DemoProjectFileSetService>(app.Services.GetRequiredService<IProjectFileSetService>());
    }

    [Fact]
    public async Task Demo_OrdersApi_HasOneDuplicateWithMaskedSecretSide()
    {
        await using var app = await DemoApp.StartAsync("--demo");
        var binding = await app.BindingAsync();

        var duplicate = Assert.Single(await app.Services.GetRequiredService<IDuplicateService>().FindAsync(binding, CancellationToken.None));

        Assert.Equal("Cache:Ttl", duplicate.Key);
        Assert.Equal(2, duplicate.Copies.Count);
        Assert.Contains(duplicate.Copies, c => c.Target.Kind == LocalTargetKind.UserSecrets && c.IsSecret);
        Assert.DoesNotContain("demo-30", duplicate.Copies.First(c => c.IsSecret).Value.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Demo_KeepThisCopy_RemovesTheOtherCopy()
    {
        await using var app = await DemoApp.StartAsync("--demo");
        var binding = await app.BindingAsync();
        var service = app.Services.GetRequiredService<IDuplicateService>();

        await service.ResolveAsync(binding, new DuplicateResolution("Cache:Ttl", binding.ValuesTarget, binding.ValuesTarget), CancellationToken.None);

        Assert.Empty(await service.FindAsync(binding, CancellationToken.None));
        var secrets = await app.Services.GetServices<ILocalTarget>().First(t => t.Kind == LocalTargetKind.UserSecrets).ReadAsync(binding.SecretsTarget, CancellationToken.None);
        Assert.DoesNotContain(secrets, v => v.Key == "Cache:Ttl");
    }

    [Fact]
    public async Task Demo_SecretCopyIntoATrackedFile_Throws()
    {
        await using var app = await DemoApp.StartAsync("--demo");
        var binding = await app.BindingAsync();
        var tracked = new LocalTargetBinding(LocalTargetKind.AppSettings, binding.ValuesTarget.ProjectPath, LocalFileFormat.NestedJson);
        var service = new AzCfg.Ui.Demo.DemoDuplicateService(app.Services.GetServices<ILocalTarget>());

        // The tracked file is not one of the demo project's bound files, so it is no valid destination.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ResolveAsync(binding, new DuplicateResolution("Cache:Ttl", binding.SecretsTarget, tracked), CancellationToken.None));
    }

    [Fact]
    public async Task Demo_FileSet_StorefrontListsAppSettingsFilesWithRoles()
    {
        await using var app = await DemoApp.StartAsync("--demo");
        var storefront = (await app.World.State.LoadBindingAsync(Path.Combine(app.Location.Workspace, "src", "Storefront.Web"), CancellationToken.None))!;
        var service = app.Services.GetRequiredService<IProjectFileSetService>();

        var set = await service.GetAsync(storefront, CancellationToken.None);

        Assert.True(set.IsDefault);
        Assert.Contains(set.Files, f => f.Role == ProjectFileRole.ValuesTarget && f.Target.ResolvedFileName == "appsettings.json");
        Assert.Contains(set.Files, f => f.Role == ProjectFileRole.SecretsTarget);
        Assert.Contains(set.Files, f => f.Role == ProjectFileRole.Included && f.Target.ResolvedFileName == "appsettings.Development.json");

        var excluded = await service.SetIncludedAsync(storefront, "appsettings.Development.json", false, CancellationToken.None);
        Assert.Contains((await service.GetAsync(excluded, CancellationToken.None)).Files, f => f.Role == ProjectFileRole.Excluded);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SetIncludedAsync(storefront, "appsettings.json", false, CancellationToken.None));
        Assert.Null((await service.ResetAsync(excluded, CancellationToken.None)).FileSet);
    }
}
