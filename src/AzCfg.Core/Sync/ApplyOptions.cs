namespace AzCfg.Core.Sync;

/// <summary>
/// What the user confirmed for <c>ISyncService.ApplyAsync</c> (see <see cref="ApplyGuard"/>). <see cref="ConfirmExistingSecrets"/>:
/// the plan may write a new version of secrets that already exist (<see cref="SyncWarningKind.SecretExists"/>).
/// </summary>
public sealed record ApplyOptions(string? ConfirmedEnvironment = null, bool ConfirmGlobal = false, bool ConfirmExistingSecrets = false);
