using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Core.UseCases;
using AzCfg.Infrastructure;
using AzCfg.Infrastructure.InMemory;
using AzCfg.Ui.Application.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AzCfg.Ui.Tests.Application.Configuration;

/// <summary>ADR 0024 D8 in the Compare adapter: the options reach Core, and the hints and results are mapped without a value.</summary>
public sealed class CompareSecretValuesTests
{
    private static readonly CompareSide Dev = new CompareSide.Environment(ConfigurationWorld.Dev);
    private static readonly CompareSide Stg = new CompareSide.Environment(ConfigurationWorld.Stg);

    private static ConfigComparisonItem Item(string key, SecretValueComparison? values, bool sameSecret = false) =>
        new(key, ComparisonKind.Same, new ComparisonValue(true, null), new ComparisonValue(true, null)) { SameSecret = sameSecret, SecretValues = values };

    private static (ICompareService Compare, RecordingComparison Core, ProjectBinding Binding) Setup(params ConfigComparisonItem[] items)
    {
        var core = new RecordingComparison(items);
        var folder = Path.Combine(Path.GetTempPath(), "azcfg-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var target = new LocalTargetBinding(LocalTargetKind.UserSecrets, Path.Combine(folder, "Crm.csproj"), LocalFileFormat.NestedJson);
        var binding = new ProjectBinding(folder, "crm", target, target, new Dictionary<string, Uri>(), "dev");
        var world = new InMemoryWorld();
        foreach (var item in items)
        {
            world.AppConfig.Set(ConfigurationWorld.Dev.StoreEndpoint.ToString(), $"crm:{item.Key}", "v");
            world.AppConfig.Set(ConfigurationWorld.Stg.StoreEndpoint.ToString(), $"crm:{item.Key}", "v");
        }

        var provider = new ServiceCollection()
            .AddAzCfg()
            .AddAzCfgInMemory(world)
            .Replace(ServiceDescriptor.Singleton<IConfigComparisonService>(core))
            .AddConfigurationServices()
            .BuildServiceProvider();
        return (provider.GetRequiredService<ICompareService>(), core, binding);
    }

    [Fact]
    public async Task CompareAsync_WithoutOptions_DoesNotAskForSecretValues()
    {
        var (compare, core, binding) = Setup(Item("Api:Key", null));

        var view = await compare.CompareAsync(binding, Dev, Stg, default);

        Assert.Equal(new CompareOptions(), Assert.Single(core.Options));
        Assert.False(view.SecretValuesCompared);
    }

    [Fact]
    public async Task CompareAsync_SecretValues_ArePassedToCore_AndMappedPerRow()
    {
        var (compare, core, binding) = Setup(Item("Same:Key", SecretValueComparison.Same, sameSecret: true), Item("Diff:Key", SecretValueComparison.Different), Item("Odd:Key", SecretValueComparison.Unreadable), Item("Name:Only", null));

        var view = await compare.CompareAsync(binding, Dev, Stg, new CompareOptions(SecretValues: true), default);

        Assert.Equal(new CompareOptions(SecretValues: true), Assert.Single(core.Options));
        Assert.True(view.SecretValuesCompared);
        Assert.Equal([SecretValueComparison.Same, SecretValueComparison.Different, SecretValueComparison.Unreadable, null], view.Rows.Select(r => r.SecretValues));
        Assert.Equal([true, false, false, false], view.Rows.Select(r => r.SameSecret));
    }

    [Fact]
    public async Task CompareAsync_SecretValues_AgainstLocal_AreNotReportedAsComparedByValue()
    {
        var (compare, _, binding) = Setup();

        var view = await compare.CompareAsync(binding, new CompareSide.Local(), Dev, new CompareOptions(SecretValues: true), default);

        Assert.False(view.SecretValuesCompared);
    }

    private sealed class RecordingComparison(IReadOnlyList<ConfigComparisonItem> items) : IConfigComparisonService
    {
        public List<CompareOptions> Options { get; } = [];

        public Task<ConfigComparison> CompareAsync(ProjectBinding binding, CompareSide left, CompareSide right, CancellationToken ct) =>
            CompareAsync(binding, left, right, new CompareOptions(), ct);

        public Task<ConfigComparison> CompareAsync(ProjectBinding binding, CompareSide left, CompareSide right, CompareOptions options, CancellationToken ct)
        {
            Options.Add(options);
            return Task.FromResult(new ConfigComparison(items, 0));
        }
    }
}
