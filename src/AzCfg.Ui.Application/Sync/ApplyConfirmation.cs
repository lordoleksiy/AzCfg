namespace AzCfg.Ui.Application.Sync;

/// <summary>
/// What the user confirmed before apply. <see cref="ExistingSecretsConfirmed"/>: the plan may write a new version of Key Vault secrets
/// that already exist or could not be checked (ADR 0018 amendment 1, A2; <see cref="ExistingSecret"/>).
/// </summary>
public sealed record ApplyConfirmation(string? TypedEnvironmentName, bool GlobalConfirmed, bool ExistingSecretsConfirmed = false);
