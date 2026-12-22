using AzCfg.Core.Map;
using AzCfg.Core.Model;

namespace AzCfg.Cli.Tests.Commands;

/// <summary>For tests of <c>diff</c> forms that must not build the map.</summary>
internal sealed class StubEnvironmentMapService : IEnvironmentMapService
{
    public Task<EnvironmentMap> GetAsync(IReadOnlyList<ConfigEnvironment> environments, EnvironmentMapOptions options, CancellationToken ct) => throw new NotSupportedException();
}
