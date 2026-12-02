using AzCfg.Core.Sync;

namespace AzCfg.Core.Layers;

/// <summary>
/// Where one key's runtime value comes from (ADR 0017 D6): its value in every layer that has it (load order),
/// <see cref="WinnerLayerIndex"/> = the last such layer (<c>null</c> when no local layer has the key), the Azure reference value
/// from the last pull (<c>null</c> when Azure has no such key or nothing was pulled) and its <see cref="Relation"/> to the winner.
/// </summary>
public sealed record KeyLayers(
    string Key,
    IReadOnlyList<KeyLayerValue> Values,
    int? WinnerLayerIndex,
    StateValue? Azure,
    AzureRelation Relation);
