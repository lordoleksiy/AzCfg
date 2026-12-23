using AzCfg.Core.Model;
using AzCfg.Core.Sync;

namespace AzCfg.Ui.Application.Configuration;

public interface ICompareService
{
    /// <summary>
    /// Remote↔Remote: two <c>ReadRemoteConfigAsync</c> + <c>EnvironmentComparer</c> (secrets by name). Local↔Remote (either
    /// order): <c>DiffAsync(binding, env)</c>, Local vs Remote ignoring Base; a local secret equals a remote one when
    /// <c>ISecretFingerprinter.Fingerprint(local)</c> == remote fingerprint; ignored keys excluded (<c>IgnoredCount</c>).
    /// Local↔Local → <see cref="ArgumentException"/>. JSON per <see cref="IConfigurationService.ToJson"/> rules.
    /// </summary>
    Task<ComparisonView> CompareAsync(ProjectBinding binding, CompareSide left, CompareSide right, CancellationToken ct);

    /// <summary>
    /// As above; with <see cref="CompareOptions.SecretValues"/> the secrets of two environments are also compared by value (they are read;
    /// ADR 0024 D8): each such row gets <see cref="CompareRow.SecretValues"/>. The default implementation ignores the options (test doubles).
    /// </summary>
    Task<ComparisonView> CompareAsync(ProjectBinding binding, CompareSide left, CompareSide right, CompareOptions options, CancellationToken ct) =>
        CompareAsync(binding, left, right, ct);
}
