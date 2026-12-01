namespace AzCfg.Core.Layers;

/// <summary>
/// One runtime configuration source of a project (ADR 0017 D6). <see cref="FileName"/> is a file name only (never a full path
/// or value); <see cref="IsBound"/> is <c>true</c> when the file is the project's values or secrets target.
/// </summary>
public sealed record ConfigLayer(ConfigLayerKind Kind, string FileName, bool IsBound);
