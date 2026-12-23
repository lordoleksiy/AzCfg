using AzCfg.Core.Mapping;
using AzCfg.Core.Model;

namespace AzCfg.Core.Sync;

/// <summary>
/// The keys a transfer between environments takes (ADR 0018 amendment 2, B5), shared by <c>promote</c> and the plan file (ADR 0024 D5).
/// </summary>
internal static class TransferSelection
{
    /// <summary>
    /// The service keys of <paramref name="source"/> that <paramref name="target"/> lacks at service scope; with
    /// <see cref="PromoteOptions.IncludeChanged"/> also those whose value differs, with <see cref="PromoteOptions.IncludeGlobal"/> the source's
    /// global keys that the target lacks at global scope (and, with both, those that differ). Secrets are compared by secret name, plain against
    /// secret as different, never by value. A global key that the source service overrides is left out. Order of <paramref name="source"/> is kept.
    /// </summary>
    public static IEnumerable<ConfigEntry> Select(IReadOnlyList<ConfigEntry> source, IReadOnlyList<ConfigEntry> target, PromoteOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var overridden = source.Where(e => e.Scope == ConfigScope.Service).Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
        return source.Where(e =>
            (e.Scope == ConfigScope.Service || (options.IncludeGlobal && !overridden.Contains(e.Key)))
            && (target.FirstOrDefault(t => t.Scope == e.Scope && t.Key == e.Key) is not { } existing || (options.IncludeChanged && Differs(e.Value, existing.Value))));
    }

    private static bool Differs(ConfigValue a, ConfigValue b) => (SecretNameOf(a), SecretNameOf(b)) switch
    {
        (null, null) => a is ConfigValue.Plain x && b is ConfigValue.Plain y && !string.Equals(x.Value, y.Value, StringComparison.Ordinal),
        var (x, y) => !string.Equals(x, y, StringComparison.Ordinal),
    };

    private static string? SecretNameOf(ConfigValue value) => value switch
    {
        ConfigValue.KeyVaultRef r => KeyMapper.SecretNameOf(r.SecretUri),
        ConfigValue.ResolvedSecret r => KeyMapper.SecretNameOf(r.SecretUri),
        _ => null,
    };
}
