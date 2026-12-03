using AzCfg.Core.Migration;

namespace AzCfg.Ui.Application.Remotes;

/// <summary>
/// One classified app setting of the Migrate view. Values are plain only: a Key Vault reference shows as its secret name
/// (<see cref="SecretName"/>, <see cref="Value"/> <c>null</c>); a secret value is never read.
/// <see cref="AppConfigurationValue"/> / <see cref="AppConfigurationSecretName"/> are set for AlreadyThere and Drift.
/// </summary>
public sealed record MigrationRow(
    string Remote,
    string Service,
    string Key,
    MigrationClassification Classification,
    string? Reason,
    string? Value,
    string? SecretName,
    string? AppConfigurationValue = null,
    string? AppConfigurationSecretName = null)
{
    public bool IsSecret => SecretName is not null;
}
