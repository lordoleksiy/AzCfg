using AzCfg.Core.Model;

namespace AzCfg.Core.Migration;

/// <summary>
/// One classified setting of one app. <see cref="Value"/> is plain or a Key Vault reference — never a resolved secret.
/// <see cref="Reason"/> is a short human explanation (e.g. "platform key", "Keep pattern WEBSITE_*", "same value in api, worker").
/// </summary>
public sealed record MigrationItem(
    string Remote,
    string Service,
    string Key,
    ConfigValue Value,
    MigrationClassification Classification,
    string? Reason = null,
    ConfigValue? AppConfigurationValue = null);
