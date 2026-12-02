using AzCfg.Core.Sync;

namespace AzCfg.Core.Layers;

/// <summary>
/// A key's value in one layer (<see cref="LayerIndex"/> into <see cref="ConfigLayers.Layers"/>). Values from user-secrets, the
/// secrets target, or of keys known as Key Vault references are <see cref="StateValue.Secret"/> (fingerprint only).
/// </summary>
public sealed record KeyLayerValue(int LayerIndex, StateValue Value);
