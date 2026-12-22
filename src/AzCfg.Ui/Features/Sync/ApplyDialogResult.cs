using AzCfg.Ui.Application.Sync;

namespace AzCfg.Ui.Features.Sync;

/// <summary>
/// What the apply dialog confirmed: the global-keys checkbox, the overwrite-existing-secrets checkbox (ADR 0018 amendment 1, A2) and the
/// keys of the changes that remain after the user removed some from this apply (<c>null</c> = none removed).
/// </summary>
public sealed record ApplyDialogResult(bool GlobalConfirmed, bool ExistingSecretsConfirmed, IReadOnlySet<string>? RemainingKeys = null)
{
    /// <summary>
    /// <paramref name="preview"/> restricted to the remaining keys (<see cref="ISyncWorkflowService.Select"/>, so counts and
    /// confirmations follow the remaining changes); the same preview when nothing was removed.
    /// </summary>
    public PushPreview Remaining(ISyncWorkflowService workflow, PushPreview preview) =>
        RemainingKeys is { } keys && preview.Changes.Any(c => !c.AwaitsVault && !keys.Contains(c.Key)) ? workflow.Select(preview, keys) : preview;
}
