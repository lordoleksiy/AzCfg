using AzCfg.Core.Map;
using AzCfg.Core.Model;

namespace AzCfg.Ui.Tests.Features.Map;

/// <summary>Returns <see cref="Map"/> or throws <see cref="Failure"/>; <see cref="SecretsGate"/> holds the reads that ask for secrets.</summary>
internal sealed class FakeEnvironmentMapService : IEnvironmentMapService
{
    public EnvironmentMap Map { get; set; } = new([], []);

    public MapSecrets Secrets { get; set; } = new([], []);

    public Exception? Failure { get; set; }

    public TaskCompletionSource? SecretsGate { get; set; }

    public List<(string[] Environments, bool Secrets)> Reads { get; } = [];

    public async Task<EnvironmentMap> GetAsync(IReadOnlyList<ConfigEnvironment> environments, EnvironmentMapOptions options, CancellationToken ct)
    {
        Reads.Add(([.. environments.Select(e => e.Name)], options.Secrets));
        if (options.Secrets && SecretsGate is { } gate)
        {
            await gate.Task.WaitAsync(ct);
        }

        if (Failure is not null)
        {
            throw Failure;
        }

        return options.Secrets ? Map with { Secrets = Secrets } : Map;
    }
}
