using AzCfg.Core.Layers;
using AzCfg.Core.Model;

namespace AzCfg.Ui.Tests.Features.Browse.Fakes;

/// <summary>Returns <see cref="Result"/> for the requested runtime environment (no layers by default) and records the calls.</summary>
internal sealed class FakeConfigLayersService : IConfigLayersService
{
    public Func<string, ConfigLayers> Result { get; set; } = runtime => new ConfigLayers(runtime, [], []);

    public List<string> Calls { get; } = [];

    public Exception? Error { get; set; }

    public Task<ConfigLayers> GetAsync(ProjectBinding binding, string runtimeEnvironment, CancellationToken ct)
    {
        Calls.Add(runtimeEnvironment);
        return Error is { } error ? Task.FromException<ConfigLayers>(error) : Task.FromResult(Result(runtimeEnvironment));
    }
}
