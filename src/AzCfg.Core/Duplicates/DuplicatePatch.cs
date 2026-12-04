using AzCfg.Core.Model;

namespace AzCfg.Core.Duplicates;

/// <summary>One file's share of a resolution; a plan is ordered destination first, removals after (ADR 0020 D3).</summary>
public sealed record DuplicatePatch(LocalTargetBinding Target, LocalPatch Patch);
