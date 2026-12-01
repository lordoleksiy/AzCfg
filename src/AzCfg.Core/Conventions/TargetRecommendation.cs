using AzCfg.Core.Model;

namespace AzCfg.Core.Conventions;

/// <summary>Where a project's values and secrets belong by convention (ADR 0017 D7); <see cref="Reason"/> is one line for the user.</summary>
public sealed record TargetRecommendation(LocalTargetBinding Values, LocalTargetBinding Secrets, string Reason);
