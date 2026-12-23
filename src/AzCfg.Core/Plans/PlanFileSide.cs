namespace AzCfg.Core.Plans;

/// <summary>The source or target of a plan. <paramref name="Label"/> = the environment's configured label (<c>ConfigEnvironment.WriteLabel</c>).</summary>
public sealed record PlanFileSide(string Environment, Uri Store, string? Label = null);
