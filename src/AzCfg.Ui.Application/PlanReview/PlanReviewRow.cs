using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Plans;
using AzCfg.Core.Sync;

namespace AzCfg.Ui.Application.PlanReview;

/// <summary>
/// One row of the Review plan tab: what a <see cref="PlanCheckRow"/> shows. Plain keys show <see cref="CurrentText"/> → <see cref="NewText"/>;
/// a sensitive row shows <see cref="SecretLine"/> instead and never a value (its texts are the mask).
/// </summary>
public sealed record PlanReviewRow(
    ScopedKey Id,
    PlanOperation Operation,
    PlanStatus Status,
    PlanReason? Reason,
    string? Message,
    bool Sensitive,
    string CurrentText,
    string? NewText,
    string? SecretName,
    string? Vault,
    SecretAction? Action,
    bool CanKeepPlain)
{
    /// <summary>
    /// Written by this tab; the row then shows what was written. A new check says "changed since the plan" about it, which would only invite the
    /// person to write it twice.
    /// </summary>
    public bool Applied { get; init; }

    public string Key => Id.Key;

    public ConfigScope Scope => Id.Scope;

    /// <summary>Only a ready row can be selected; the others say why in <see cref="Message"/>.</summary>
    public bool Selectable => !Applied && Status == PlanStatus.Ready;

    public bool NeedsInput => !Applied && Status == PlanStatus.RequiresInput;

    /// <summary>Changed in Azure since the plan was made: shows the current value and offers Plan again.</summary>
    public bool IsStale => !Applied && Status == PlanStatus.Blocked && Reason == PlanReason.Stale;

    public bool NeedsVault => !Applied && Status == PlanStatus.Blocked && Reason == PlanReason.VaultUnknown;

    public string ScopeText => Scope == ConfigScope.Global ? "global" : "service";

    public string OperationText => (Operation, Sensitive) switch
    {
        (PlanOperation.Delete, _) => "Delete",
        (PlanOperation.Reference, _) => "Link secret",
        (PlanOperation.Set, true) when SecretName is not null => "Set secret",
        _ => "Set",
    };

    /// <summary>"New secret NAME in VAULT" / "New version of …" / "Link to existing secret …"; <c>null</c> without a secret.</summary>
    public string? SecretLine => SecretName is null
        ? null
        : $"{PlanReviewText.Action(Action, Operation)} {SecretName}" + (Vault is null ? string.Empty : $" in {Vault}");
}
