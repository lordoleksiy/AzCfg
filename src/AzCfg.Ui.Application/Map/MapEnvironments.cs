using AzCfg.Core.Model;

namespace AzCfg.Ui.Application.Map;

/// <summary>Decides when the map must be read again.</summary>
public static class MapEnvironments
{
    /// <summary>Equal when both lists hold equal environments in the same order.</summary>
    public static bool Same(IReadOnlyList<ConfigEnvironment>? a, IReadOnlyList<ConfigEnvironment>? b) =>
        ReferenceEquals(a, b) || (a is not null && b is not null && a.SequenceEqual(b));
}
