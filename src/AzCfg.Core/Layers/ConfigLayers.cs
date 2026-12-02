namespace AzCfg.Core.Layers;

/// <summary>
/// The configuration layers of a project for a runtime environment (ADR 0017 D6): existing layers in .NET load order and every
/// key found in them or in the Azure reference, ordered by key (ordinal). Read-only; never carries a secret value.
/// </summary>
public sealed record ConfigLayers(string RuntimeEnvironment, IReadOnlyList<ConfigLayer> Layers, IReadOnlyList<KeyLayers> Keys);
