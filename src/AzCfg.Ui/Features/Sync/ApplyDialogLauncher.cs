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
    public static Task<ApplyDialogResult?> ShowApplyAsync(this IDialogService dialogs, string target, PushPreview preview, string? notice = null) =>
        dialogs.ShowApplyAsync(target, preview.Changes, preview.Plan.TouchesGlobal, PlanRows.ExistingSecrets(preview.Plan), notice);

    /// <summary>As above, for changes that do not come from a push preview (the Review plan tab).</summary>
    public static async Task<ApplyDialogResult?> ShowApplyAsync(
        this IDialogService dialogs, string target, IReadOnlyList<ChangeRow> changes, bool touchesGlobal, IReadOnlyList<ExistingSecret> existingSecrets, string? notice = null)
    {
        var dialog = await dialogs.ShowDialogAsync<ApplyDialog>(o =>
        {
            o.Header.Title = $"Apply to {target}";
            o.Width = "min(960px, 90vw)";
            o.Parameters.Add(nameof(ApplyDialog.Environment), target);
            o.Parameters.Add(nameof(ApplyDialog.Changes), changes);
            o.Parameters.Add(nameof(ApplyDialog.TouchesGlobal), touchesGlobal);
            o.Parameters.Add(nameof(ApplyDialog.Notice), notice);
            o.Parameters.Add(nameof(ApplyDialog.ExistingSecrets), existingSecrets);
        });
        return dialog.Cancelled ? null : dialog.GetValue<ApplyDialogResult>();
    }
}
