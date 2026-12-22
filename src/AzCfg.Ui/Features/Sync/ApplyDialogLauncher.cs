using AzCfg.Ui.Application.Sync;
using Microsoft.FluentUI.AspNetCore.Components;

namespace AzCfg.Ui.Features.Sync;

/// <summary>Shows the apply review (<see cref="ApplyDialog"/>) in its large size; shared by Push and Migrate.</summary>
public static class ApplyDialogLauncher
{
    /// <summary>
    /// Opens the review of <paramref name="preview"/> for <paramref name="target"/>. <c>null</c> when cancelled; else the confirmations and
    /// the keys that remain after the user removed changes.
    /// </summary>
    public static async Task<ApplyDialogResult?> ShowApplyAsync(this IDialogService dialogs, string target, PushPreview preview, string? notice = null)
    {
        var dialog = await dialogs.ShowDialogAsync<ApplyDialog>(o =>
        {
            o.Header.Title = $"Apply to {target}";
            o.Width = "min(960px, 90vw)";
            o.Parameters.Add(nameof(ApplyDialog.Environment), target);
            o.Parameters.Add(nameof(ApplyDialog.Changes), preview.Changes);
            o.Parameters.Add(nameof(ApplyDialog.TouchesGlobal), preview.Plan.TouchesGlobal);
            o.Parameters.Add(nameof(ApplyDialog.Notice), notice);
            o.Parameters.Add(nameof(ApplyDialog.ExistingSecrets), PlanRows.ExistingSecrets(preview.Plan));
        });
        return dialog.Cancelled ? null : dialog.GetValue<ApplyDialogResult>();
    }
}
