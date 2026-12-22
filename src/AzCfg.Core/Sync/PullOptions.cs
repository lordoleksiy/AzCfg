namespace AzCfg.Core.Sync;

/// <summary>
/// Options of <c>ISyncService.PullAsync</c> (ADR 0017 D5). <see cref="Force"/> overwrites unpushed local changes.
/// <see cref="ConfirmedEnvironment"/> is the environment name the user typed: required (ignoring case) to pull a protected
/// environment into an <see cref="Model.LocalTargetKind.AppSettings"/> target, else the pull is blocked with
/// <see cref="PullBlockReason.EnvironmentNotConfirmed"/>. <see cref="ConfirmUnmanaged"/> (or <see cref="Force"/>) lets a pull without a
/// snapshot remove or change local keys, else it is blocked with <see cref="PullBlockReason.UnmanagedLocalKeys"/>.
/// </summary>
public sealed record PullOptions(bool Force = false, string? ConfirmedEnvironment = null, bool ConfirmUnmanaged = false);
