using AzCfg.Core.Model;

namespace AzCfg.Core.Duplicates;

/// <summary>One copy of a key in a file; <see cref="IsSecret"/> per <c>LocalSecrecy</c> (display masking). <see cref="Line"/> is 1-based when known. The value prints as <c>***</c>.</summary>
public sealed record LocalCopy(LocalTargetBinding Target, LocalValue Value, bool IsSecret, int? Line = null);
