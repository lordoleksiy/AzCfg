using AzCfg.Core.Model;
using AzCfg.Core.Sync;

namespace AzCfg.Core.UseCases;

public interface IConfigComparisonService
{
    /// <summary>
    /// Compares two sides. Local to environment: local files vs remote, secrets equal by fingerprint. Environment to
    /// environment: effective remote configurations, secrets equal by secret name. Local to Local throws
    /// <see cref="ArgumentException"/>. Secret values are never returned.
    /// </summary>
    Task<ConfigComparison> CompareAsync(ProjectBinding binding, CompareSide left, CompareSide right, CancellationToken ct);

    /// <summary>
    /// As the overload above; with <see cref="CompareOptions.SecretValues"/> two environments are also compared by secret value (ADR 0024
    /// D8). With a local side the option changes nothing: those secrets are compared by fingerprint already. The default implementation
    /// ignores the options (for test doubles).
    /// </summary>
    Task<ConfigComparison> CompareAsync(ProjectBinding binding, CompareSide left, CompareSide right, CompareOptions options, CancellationToken ct) =>
        CompareAsync(binding, left, right, ct);
}
