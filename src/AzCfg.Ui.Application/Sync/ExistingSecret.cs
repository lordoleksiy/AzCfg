namespace AzCfg.Ui.Application.Sync;

/// <summary>A Key Vault secret a selected change would write a new version of (<c>SecretExists</c> warning): the key, the vault host and the secret name.</summary>
public sealed record ExistingSecret(string Key, string Vault, string Name);
