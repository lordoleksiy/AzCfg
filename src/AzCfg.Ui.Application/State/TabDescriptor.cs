namespace AzCfg.Ui.Application.State;

/// <summary>What a tab shows; also the dedupe key of <see cref="TabsState.Open"/>. <paramref name="PlanId"/> identifies a Review plan tab.</summary>
public sealed record TabDescriptor(TabKind Kind, string? ProjectId = null, string? PlanId = null);
