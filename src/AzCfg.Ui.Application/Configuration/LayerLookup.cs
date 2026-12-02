using AzCfg.Core.Layers;
using AzCfg.Core.Sync;

namespace AzCfg.Ui.Application.Configuration;

/// <summary>Pure lookups over <see cref="ConfigLayers"/> for the Layers filter and the inspector's Layers section (ADR 0017 D6).</summary>
public static class LayerLookup
{
    /// <summary>The index of the layer read from <paramref name="fileName"/> (ignore case); <c>null</c> when no such layer was loaded.</summary>
    public static int? IndexOf(ConfigLayers layers, string fileName)
    {
        ArgumentNullException.ThrowIfNull(layers);
        for (var i = 0; i < layers.Layers.Count; i++)
        {
            if (string.Equals(layers.Layers[i].FileName, fileName, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return null;
    }

    /// <summary>The layers of <paramref name="key"/> (ordinal); <c>null</c> when no layer and no Azure reference has it.</summary>
    public static KeyLayers? Of(ConfigLayers layers, string key)
    {
        ArgumentNullException.ThrowIfNull(layers);
        return layers.Keys.FirstOrDefault(k => string.Equals(k.Key, key, StringComparison.Ordinal));
    }

    /// <summary>The value of <paramref name="key"/> in layer <paramref name="index"/>; <c>null</c> when that layer does not set it.</summary>
    public static StateValue? ValueIn(ConfigLayers layers, string key, int index) =>
        Of(layers, key)?.Values.FirstOrDefault(v => v.LayerIndex == index)?.Value;

    /// <summary>Keys set in the layer read from <paramref name="fileName"/> (ordinal order); empty when the layer is not loaded.</summary>
    public static IReadOnlyList<string> KeysIn(ConfigLayers layers, string fileName) =>
        IndexOf(layers, fileName) is { } index
            ? [.. layers.Keys.Where(k => k.Values.Any(v => v.LayerIndex == index)).Select(k => k.Key)]
            : [];

    /// <summary>A plain value as is, a secret as the mask; never a secret value (the layers carry only fingerprints).</summary>
    public static string Display(StateValue value) => value switch
    {
        StateValue.Plain plain => plain.Value,
        _ => Security.SecretPolicy.Mask,
    };
}
