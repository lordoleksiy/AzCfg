namespace AzCfg.Ui.Features.Sync;

/// <summary>What the apply dialog confirmed: the global-keys checkbox and the overwrite-existing-secrets checkbox (ADR 0018 amendment 1, A2).</summary>
public sealed record ApplyDialogResult(bool GlobalConfirmed, bool ExistingSecretsConfirmed);
