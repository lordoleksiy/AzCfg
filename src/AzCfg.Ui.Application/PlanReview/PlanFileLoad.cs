using AzCfg.Core.Model;
using AzCfg.Core.Plans;

namespace AzCfg.Ui.Application.PlanReview;

/// <summary>A plan file read and matched with its project, or <paramref name="Error"/> saying why not (never a value from the file).</summary>
public sealed record PlanFileLoad(PlanFile? File, ProjectBinding? Binding, string? Error)
{
    public static PlanFileLoad Failed(string error) => new(null, null, error);
}
