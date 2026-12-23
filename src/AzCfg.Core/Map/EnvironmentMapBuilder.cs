using AzCfg.Core.Health;
using AzCfg.Core.Layers;
using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;

namespace AzCfg.Core.Map;

/// <summary>Builds the columns, services and rows of the map from what was read (pure; ADR 0023 D1–D4).</summary>
public static class EnvironmentMapBuilder
{
    public const string LocalName = "local";
    public const string GlobalName = "global";

    public static EnvironmentMap Build(
        IReadOnlyList<StoreRead> reads, IReadOnlyDictionary<string, LocalServiceValues> locals, IReadOnlyList<string>? services = null)
    {
        ArgumentNullException.ThrowIfNull(reads);
        ArgumentNullException.ThrowIfNull(locals);

        List<MapColumn> columns = [new(LocalName, true, false, EnvironmentAccess.Ok)];
        columns.AddRange(reads.Select(r => new MapColumn(
            r.Environment.Name, false, r.Environment.IsProtected, r.Failure?.Access ?? EnvironmentAccess.Ok, r.Failure?.Reason)));

        var stores = reads.Select(r => r.Failure is null ? Effective(r) : null).ToList();
        var globals = stores.Select(s => s?.GetValueOrDefault("")).ToList();
        var names = stores.Where(s => s is not null).SelectMany(s => s!.Keys).Distinct(StringComparer.Ordinal)
            .Where(n => services is null || services.Contains(n.Length == 0 ? GlobalName : n, StringComparer.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal);

        return new(columns, [.. names.Select(name =>
        {
            var local = name.Length == 0 ? null : locals.GetValueOrDefault(name);
            var own = stores.Select(s => s?.GetValueOrDefault(name)).ToList();
            var layers = local?.Layers?.Keys.ToDictionary(k => k.Key, StringComparer.OrdinalIgnoreCase);
            var rows = own.Where(o => o is not null).SelectMany(o => o!.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
                .Select(key => Row(key, stores, own, globals, local, layers))
                .ToList();
            return new MapService(name.Length == 0 ? GlobalName : name, name.Length == 0, local?.Project, rows);
        })]);
    }

    /// <summary>Entries by service ("" = global) and key, after label selection.</summary>
    private static Dictionary<string, Dictionary<string, ConfigEntry>> Effective(StoreRead read) => read.Entries
        .GroupBy(e => e.Service ?? "", StringComparer.Ordinal)
        .ToDictionary(
            g => g.Key,
            g => LabelSelector.Select(g.Select(e => e.Entry), read.Environment).Entries.ToDictionary(e => e.Key, StringComparer.Ordinal),
            StringComparer.Ordinal);

    private static MapRow Row(
        string key,
        List<Dictionary<string, Dictionary<string, ConfigEntry>>?> stores,
        List<Dictionary<string, ConfigEntry>?> own,
        List<Dictionary<string, ConfigEntry>?> globals,
        LocalServiceValues? local,
        Dictionary<string, KeyLayers>? layers)
    {
        var entries = own.Select((o, i) => o?.GetValueOrDefault(key) ?? globals[i]?.GetValueOrDefault(key)).ToList();
        var reference = entries.First(e => e is not null)!;
        List<MapCell?> cells = [LocalCell(key, reference, entries.Any(e => e is not null && SecretUri(e.Value) is not null), local, layers)];
        var secrets = entries.Select(e => e is null ? null : SecretVaults.ReferencedUri(e.Value)).ToList();
        cells.AddRange(entries.Select((e, i) => stores[i] is null
            ? new MapCell(MapRelation.Unavailable)
            : Cell(e, reference) with { SameSecret = secrets[i] is { } uri && secrets.Where((other, j) => j != i && other is not null).Any(other => SecretVaults.SameSecret(uri, other!)) }));

        var ignored = IgnoreRules.IsIgnored(local?.Ignore, key, ConfigScope.Service);
        return new(
            key,
            cells,
            !ignored && cells.Skip(1).Any(c => c!.Relation == MapRelation.Missing),
            !ignored && cells.Skip(1).Any(c => c!.Relation == MapRelation.Different),
            ignored);
    }

    private static MapCell Cell(ConfigEntry? entry, ConfigEntry reference)
    {
        if (entry is null)
        {
            return new(MapRelation.Missing);
        }

        var secret = SecretUri(entry.Value);
        return new(Same(entry.Value, reference.Value) ? MapRelation.Same : MapRelation.Different)
        {
            Plain = (entry.Value as ConfigValue.Plain)?.Value,
            IsSecret = secret is not null,
            SecretName = secret is null ? null : KeyMapper.TrySecretNameOf(secret),
            Vault = secret is not { IsAbsoluteUri: true } ? null : new Uri(secret.GetLeftPart(UriPartial.Authority)),
            Scope = entry.Scope,
            Label = entry.Label,
        };
    }

    /// <summary>The rule of <see cref="EnvironmentComparer"/>; a malformed reference equals only the same URI.</summary>
    private static bool Same(ConfigValue a, ConfigValue b) =>
        SecretUri(a) is { } x && SecretUri(b) is { } y && (KeyMapper.TrySecretNameOf(x) is null || KeyMapper.TrySecretNameOf(y) is null)
            ? x == y
            : EnvironmentComparer.SameValue(a, b);

    private static MapCell? LocalCell(string key, ConfigEntry reference, bool secretRemotely, LocalServiceValues? local, Dictionary<string, KeyLayers>? layers)
    {
        if (local is { Unreadable: true })
        {
            return new(MapRelation.Unavailable);
        }

        if (layers is null)
        {
            return null;
        }

        if (layers.GetValueOrDefault(key) is not { WinnerLayerIndex: { } winner } found)
        {
            return new(MapRelation.Missing);
        }

        var source = local!.Layers!.Layers[winner].FileName;
        return secretRemotely || found.Values[^1].Value is not StateValue.Plain plain
            ? new(MapRelation.NotCompared) { IsSecret = true, Source = source }
            : new(Same(new ConfigValue.Plain(plain.Value), reference.Value) ? MapRelation.Same : MapRelation.Different)
            {
                Plain = plain.Value,
                Source = source,
            };
    }

    private static Uri? SecretUri(ConfigValue value) => value switch
    {
        ConfigValue.KeyVaultRef r => r.SecretUri,
        ConfigValue.ResolvedSecret r => r.SecretUri,
        _ => null,
    };
}
