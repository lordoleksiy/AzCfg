using AzCfg.Core.Model;

namespace AzCfg.Core.Duplicates;

/// <summary>
/// How to resolve <see cref="LocalCopies"/> (ADR 0020 D3). <paramref name="Source"/> is the copy whose value survives;
/// <paramref name="Destination"/> is where it ends up. Equal = "Keep this copy"; different = "Move to".
/// </summary>
public sealed record DuplicateResolution(string Key, LocalTargetBinding Source, LocalTargetBinding Destination);
