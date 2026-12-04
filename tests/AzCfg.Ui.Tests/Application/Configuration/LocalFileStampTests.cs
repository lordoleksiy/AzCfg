using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Infrastructure;
using AzCfg.Infrastructure.InMemory;
using AzCfg.Ui.Application.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AzCfg.Ui.Tests.Application.Configuration;

public sealed class LocalFileStampTests
{
    private readonly StampedPatchableTarget _target = new();
    private readonly LocalTargetBinding _values = new(LocalTargetKind.AppSettings, Path.Combine(Path.GetTempPath(), "Crm.csproj"), LocalFileFormat.NestedJson);
    private readonly ServiceProvider _provider;

    public LocalFileStampTests()
    {
        _provider = new ServiceCollection().AddSingleton<ILocalTarget>(_target).AddAzCfg().AddAzCfgInMemory(new InMemoryWorld())
            .AddConfigurationServices().BuildServiceProvider();
    }

    private ProjectBinding Binding => new(Path.GetTempPath(), "crm", _values, _values, new Dictionary<string, Uri>(), "dev");

    private ILocalValuesService Local => _provider.GetRequiredService<ILocalValuesService>();

    /// <summary>Opening the view reads the local files and records their stamps.</summary>
    private Task OpenViewAsync() =>
        _provider.GetRequiredService<IConfigurationService>().LoadAsync(Binding, ConfigurationWorld.Dev, default);

    [Fact]
    public async Task Set_FileChangedAfterTheViewRead_IsRefusedWithTheFileNameAndWritesNothing()
    {
        await OpenViewAsync();
        _target.EditOutsideAzcfg("B", "2");

        var error = await Assert.ThrowsAsync<LocalFileChangedException>(() => Local.SetPlainAsync(Binding, "A", "9", default));

        Assert.Equal(_values.ResolvedFileName, error.FileName);
        Assert.Equal(0, _target.Patches);
        Assert.Equal([("A", "1"), ("B", "2")], _target.Values.Select(v => (v.Key, v.Value)).Order());
    }

    [Fact]
    public async Task Set_AfterTheFilesWereReadAgain_Succeeds_AndOwnWritesKeepTheStampCurrent()
    {
        await OpenViewAsync();
        _target.EditOutsideAzcfg("B", "2");
        await OpenViewAsync();

        await Local.SetPlainAsync(Binding, "A", "9", default);
        await Local.SetPlainAsync(Binding, "A", "10", default);

        Assert.Equal(2, _target.Patches);
        Assert.Equal("10", _target.Values.Single(v => v.Key == "A").Value);
    }

    [Fact]
    public async Task Set_WithoutAnEarlierRead_IsNotRefused()
    {
        await Local.SetPlainAsync(Binding, "A", "9", default);

        Assert.Equal(1, _target.Patches);
    }
}
