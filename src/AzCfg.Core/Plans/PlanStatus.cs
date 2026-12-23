namespace AzCfg.Core.Plans;

/// <summary>Whether a row can be applied now; always computed, never trusted from the file (ADR 0024 D3).</summary>
public enum PlanStatus
{
    Ready,
    RequiresInput,
    Blocked,
    NoChange,
}
